using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Compute render pass that traces inline hardware reflection rays against the scene acceleration structure
/// and blends Fresnel-attenuated reflections into HDR color.
/// </summary>
internal sealed class RayTracedReflectionsPass(RendererOptions options) : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private const uint GroupSize = 8u;

    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _hdrColor;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;
    private readonly uint[] _rootConstScratch = new uint[40];

    /// <inheritdoc />
    public string Name => "RayTracedReflectionsPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Lighting;

    /// <inheritdoc />
    public int Order => 22;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _normalDepth = builder.FindTexture("NormalDepth");
        _hdrColor = builder.FindTexture("HdrColor");
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_hdrColor, RhiResourceState.UnorderedAccess);
    }

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        _device = device;
        if (!device.Capabilities.SupportsRayTracing || device is not IRhiRayTracingCapability)
        {
            return;
        }

        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var oldPipeline = _pipeline;
        var cs = compiler.Compile(new ShaderCompileRequest(
            "AibouRayTracedReflectionsCS",
            BuiltInShaders.SelectSource(device, RayTracedReflectionsShader.Hlsl, RayTracedReflectionsShader.Wgsl),
            "RayTracedReflectionsCS",
            ShaderStage.Compute));
        _pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = cs.Bytecode,
            EntryPoint = "RayTracedReflectionsCS",
            DebugName = "RayTracedReflectionsCSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if (!options.EnableRayTracedReflections || !_pipeline.IsValid || options.RtReflectionIntensity <= 0.001f)
        {
            return;
        }

        RayTracingSceneCache? rtCache = ctx.Renderer.RayTracingScene;
        if (rtCache is null || !rtCache.EnsureUpdated(ctx))
        {
            return;
        }

        ref readonly var cam = ref ctx.Scene.Camera;
        Matrix4x4 proj = cam.UnjitteredProjectionMatrix == default ? cam.ProjectionMatrix : cam.UnjitteredProjectionMatrix;
        if (!Matrix4x4.Invert(cam.ViewMatrix * proj, out Matrix4x4 invViewProj))
        {
            return;
        }

        Vector3 lightDir = ctx.Scene.SunLight.Direction;
        Vector3 toSun = lightDir.LengthSquared() > 1e-6f ? Vector3.Normalize(-lightDir) : Vector3.UnitY;
        Vector3 camForward = cam.Target - cam.Position;
        camForward = camForward.LengthSquared() > 1e-6f ? Vector3.Normalize(camForward) : -Vector3.UnitZ;

        RhiTextureHandle normalDepth = ctx.GetTexture(_normalDepth);
        RhiTextureHandle hdrColor = ctx.GetTexture(_hdrColor);
        uint width = ctx.RenderWidth;
        uint height = ctx.RenderHeight;

        var rc = new RayTracedReflectionsRootConstants
        {
            InvViewProj = Matrix4x4.Transpose(invViewProj),
            CameraPosAndBias = new Vector4(cam.Position, MathF.Max(0.001f, options.RtShadowBias)),
            CameraForwardAndMaxDist = new Vector4(camForward, MathF.Max(0.1f, options.RtShadowMaxDistance)),
            SkyZenithAndIntensity = new Vector4(0.18f, 0.38f, 0.72f, Math.Clamp(options.RtReflectionIntensity, 0f, 1f)),
            ToSunAndSunIntensity = new Vector4(toSun, MathF.Max(0f, ctx.Scene.SunLight.Intensity)),
            NormalDepthIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            HdrColorUavIndex = ctx.Renderer.RhiDevice.GetBindlessUavIndex(hdrColor).Index,
            TlasSrvIndex = rtCache.TlasSrvIndex,
            Width = width,
            Height = height
        };

        var cmd = ctx.CommandList;
        cmd.SetPipeline(_pipeline);
        MemoryMarshal.Cast<RayTracedReflectionsRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch);
        cmd.Dispatch((width + GroupSize - 1u) / GroupSize, (height + GroupSize - 1u) / GroupSize, 1u);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }

        if (_pipeline.IsValid)
        {
            device.DestroyPipeline(_pipeline);
        }

        _pipeline = RhiPipelineHandle.Invalid;
        _device = null;
    }
}
