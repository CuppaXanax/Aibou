using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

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
    private IRHIDevice? _device;
    private RHIPipelineHandle _pipeline;
    private const int RootConstantCount = 36;
    private readonly uint[] _rootConstScratch = new uint[RootConstantCount];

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
        builder.UseTexture(_normalDepth, RHIResourceState.ShaderResource);
        builder.UseTexture(_hdrColor, RHIResourceState.UnorderedAccess);
        RaySurfaceInputs.Declare(builder, options);
    }

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        _device = device;
        if (!device.Capabilities.SupportsRayTracing || device is not IRHIRayTracingCapability)
        {
            return;
        }

        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var oldPipeline = _pipeline;
        var cs = RayTracedReflectionsShader.Module.CompileShader(device, compiler,
            RayTracedReflectionsShader.Entries.RayTracedReflectionsCS, "AibouRayTracedReflectionsCS");
        _pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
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
        Matrix4x4 proj = cam.ProjectionMatrix;
        if (!Matrix4x4.Invert(cam.ViewMatrix * proj, out Matrix4x4 invViewProj))
        {
            return;
        }

        Vector3 camForward = cam.Target - cam.Position;
        camForward = camForward.LengthSquared() > 1e-6f ? Vector3.Normalize(camForward) : -Vector3.UnitZ;

        RHITextureHandle normalDepth = ctx.GetTexture(_normalDepth);
        RHITextureHandle hdrColor = ctx.GetTexture(_hdrColor);
        uint width = ctx.RenderWidth;
        uint height = ctx.RenderHeight;

        var rc = new RayTracedReflectionsRootConstants
        {
            InvViewProj = Matrix4x4.Transpose(invViewProj),
            CameraPosAndBias = new Vector4(cam.Position, MathF.Max(0.001f, options.RtShadowBias)),
            CameraForwardAndMaxDist = new Vector4(camForward, MathF.Max(0.1f, options.RtShadowMaxDistance)),
            Intensity = Math.Clamp(options.RtReflectionIntensity, 0f, 1f),
            SunShadows = ctx.Scene.SunLight.CastsShadows ? 1u : 0u,
            RecordIndex = rtCache.RecordSrvIndex,
            NormalDepthIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(normalDepth).Index,
            HdrColorUavIndex = ctx.Renderer.RHIDevice.GetBindlessUavIndex(hdrColor).Index,
            TlasSrvIndex = rtCache.TlasSrvIndex,
            Width = width,
            Height = height,
            NearPlane = cam.NearPlane,
            IsOrthographic = cam.ProjectionType == CameraProjectionType.Orthographic ? 1u : 0u
        };

        var cmd = ctx.CommandList;
        cmd.SetPipeline(_pipeline);
        MemoryMarshal.Cast<RayTracedReflectionsRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch);
        ctx.Renderer.FrameObjects!.BindRaySurfaceConstants(ctx);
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

        _pipeline = RHIPipelineHandle.Invalid;
        _device = null;
    }
}
