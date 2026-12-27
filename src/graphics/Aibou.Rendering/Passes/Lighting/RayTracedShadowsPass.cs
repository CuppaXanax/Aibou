using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Compute render pass that dispatches inline hardware ray-traced directional shadows against the scene
/// acceleration structure and composites occlusion into HDR color.
/// </summary>
internal sealed class RayTracedShadowsPass(RendererOptions options) : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private const uint GroupSize = 8u;

    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _indirectColor;
    private IRhiDevice? _device;
    private RhiPipelineHandle _pipeline;
    private const int RootConstantCount = 40;
    private readonly uint[] _rootConstScratch = new uint[RootConstantCount];

    /// <inheritdoc />
    public string Name => "RayTracedShadowsPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Lighting;

    /// <inheritdoc />
    public int Order => 21;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _normalDepth = builder.FindTexture("NormalDepth");
        _hdrColor = builder.FindTexture("HdrColor");
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        _indirectColor = builder.FindTexture("IndirectColor");
        builder.UseTexture(_hdrColor, RhiResourceState.UnorderedAccess);
        builder.UseTexture(_indirectColor, RhiResourceState.ShaderResource);
        RaySurfaceInputs.Declare(builder, options);
        RaySurfaceInputs.Use(builder, "HairShadowMask");
    }

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        _device = device;
        if (!device.Capabilities.SupportsRayTracing || device is not IRhiRayTracingCapability)
        {
            return;
        }

        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var oldPipeline = _pipeline;
        var cs = RayTracedShadowsShader.Module.CompileShader(device, compiler,
            RayTracedShadowsShader.Entries.RayTracedShadowsCS, "AibouRayTracedShadowsCS");
        _pipeline = device.CreateComputePipeline(new RhiComputePipelineDesc
        {
            ComputeShaderBytecode = cs.Bytecode,
            EntryPoint = "RayTracedShadowsCS",
            DebugName = "RayTracedShadowsCSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if (!options.EnableRayTracedShadows || !_pipeline.IsValid || !ctx.Scene.SunLight.CastsShadows)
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

        Vector3 lightDir = ctx.Scene.SunLight.Direction;
        if (lightDir.LengthSquared() < 1e-6f)
        {
            return;
        }

        Vector3 toLight = Vector3.Normalize(-lightDir);
        Vector3 camForward = cam.Target - cam.Position;
        camForward = camForward.LengthSquared() > 1e-6f ? Vector3.Normalize(camForward) : -Vector3.UnitZ;

        RhiTextureHandle normalDepth = ctx.GetTexture(_normalDepth);
        RhiTextureHandle hdrColor = ctx.GetTexture(_hdrColor);
        uint width = ctx.RenderWidth;
        uint height = ctx.RenderHeight;

        var rc = new RayTracedShadowsRootConstants
        {
            InvViewProj = Matrix4x4.Transpose(invViewProj),
            CameraPosAndBias = new Vector4(cam.Position, MathF.Max(0.001f, options.RtShadowBias)),
            CameraForwardAndMaxDist = new Vector4(camForward, MathF.Max(0.1f, options.RtShadowMaxDistance)),
            ToLight = new Vector4(toLight, 0f),
            NormalDepthIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            HdrColorUavIndex = ctx.Renderer.RhiDevice.GetBindlessUavIndex(hdrColor).Index,
            TlasSrvIndex = rtCache.TlasSrvIndex,
            RecordIndex = rtCache.RecordSrvIndex,
            OpaqueShadowCastersOnly = rtCache.OpaqueShadowCastersOnly ? 1u : 0u,
            IndirectColorIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(ctx.GetTexture(_indirectColor)).Index,
            Width = width,
            Height = height,
            NearPlane = cam.NearPlane,
            IsOrthographic = cam.ProjectionType == CameraProjectionType.Orthographic ? 1u : 0u
        };

        var cmd = ctx.CommandList;
        cmd.SetPipeline(_pipeline);
        MemoryMarshal.Cast<RayTracedShadowsRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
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

        _pipeline = RhiPipelineHandle.Invalid;
        _device = null;
    }
}
