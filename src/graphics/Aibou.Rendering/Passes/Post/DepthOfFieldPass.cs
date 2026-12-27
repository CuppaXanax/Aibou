using System.Runtime.InteropServices;
using System.Numerics;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Evaluates thin-lens Circle-of-Confusion and a 16-tap golden-angle Vogel-disk bokeh gather in HDR before bloom and tone mapping.
/// </summary>
internal sealed class DepthOfFieldPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _target;

    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _dofPipeline;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[1];
    private const int RootConstantWordCount = 16;
    private const int MaximumBokehBladeCount = 11;
    private readonly uint[] _rootConstScratch = new uint[RootConstantWordCount];
    private readonly PostProcessProfile _sceneBaseProfile = new("Scene DoF");
    private readonly PostProcessProfile[] _viewProfileScratch = CreateViewProfileScratch();

    private static PostProcessProfile[] CreateViewProfileScratch()
    {
        var profiles = new PostProcessProfile[RenderScene.MaxViews + 1];
        for (int i = 0; i < profiles.Length; i++)
        {
            profiles[i] = new PostProcessProfile($"View DoF {i}");
        }
        return profiles;
    }

    /// <summary>The graph pass name.</summary>
    public string Name => "DepthOfFieldPass";

    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;

    /// <summary>Runs after TAA and before motion blur and bloom.</summary>
    public int Order => -40;

    /// <summary>Declares the HDR input, normal-depth input, and DoF output target.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("TaaHistory");
        if (!_source.IsValid)
        {
            _source = builder.FindTexture("CustomPostBeforeTemporal");
        }

        if (!_source.IsValid)
        {
            _source = builder.FindTexture("SsrColor");
        }

        if (!_source.IsValid)
        {
            _source = builder.FindTexture("HdrColor");
        }

        _normalDepth = builder.FindTexture("NormalDepth");
        _target = builder.DeclareTransientTexture("DofColor",
            new RHITextureDesc(builder.PostWidth, builder.PostHeight, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "DofColor"));

        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RHIResourceState.ShaderResource);
        builder.UseTexture(_target, RHIResourceState.RenderTarget);
    }

    /// <summary>Executes the HDR bokeh depth-of-field pass.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteDepthOfField(ctx, ctx.GetTexture(_source), ctx.GetTexture(_normalDepth), ctx.GetTexture(_target));

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var oldPipeline = _dofPipeline;
        var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.DepthOfField, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _dofPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "DofVS",
            PixelEntryPoint = "DofPS",
            DebugName = "DepthOfFieldPSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_dofPipeline.IsValid)
        {
            device.DestroyPipeline(_dofPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteDepthOfField(RenderGraphContext ctx, RHITextureHandle source, RHITextureHandle normalDepth, RHITextureHandle target)
    {
        uint w = ctx.PostWidth;
        uint h = ctx.PostHeight;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, w, h));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)w, (int)h));
        cmd.SetPipeline(_dofPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, normalDepth);

        PostProcessProfile? profile = ResolveViewProfile(ctx);
        var rc = new DepthOfFieldRootConstants
        {
            ColorTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index,
            DepthTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(normalDepth).Index,
            FocusDistance = FiniteClamp(profile?.DofFocusDistance ?? ctx.Renderer.Options.DofFocusDistance,
                10f, 0.05f, 100_000f),
            FocalRange = FiniteClamp(profile?.DofFocalRange ?? ctx.Renderer.Options.DofFocalRange,
                6f, 0.05f, 100_000f),
            MaxBlurRadius = FiniteClamp(profile?.DofMaxBlurRadius ?? ctx.Renderer.Options.DofMaxBlurRadius,
                8f, 0f, 256f),
            InvWidth = 1.0f / System.Math.Max(1u, w),
            InvHeight = 1.0f / System.Math.Max(1u, h),
            BokehIntensity = FiniteClamp(profile?.BokehIntensity ?? 0.15f, 0.15f, 0f, 4f),
            BokehThreshold = FiniteClamp(profile?.BokehThreshold ?? 0f, 0f, 0f, 65_504f),
            BokehAnamorphicRatio = FiniteClamp(profile?.BokehAnamorphicRatio ?? 1f, 1f, 0.25f, 4f),
            BokehRotationRadians = float.IsFinite(profile?.BokehRotationRadians ?? 0f)
                ? profile?.BokehRotationRadians ?? 0f : 0f,
            BokehBladeCount = (uint)Math.Clamp(profile?.BokehBladeCount ?? 0, 0, MaximumBokehBladeCount)
        };
        MemoryMarshal.Cast<DepthOfFieldRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch);
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

    private PostProcessProfile? ResolveViewProfile(RenderGraphContext ctx)
    {
        int overrideIndex = ctx.ViewIndex + 1;
        PostProcessCameraOverride? cameraOverride = overrideIndex >= 0 &&
            overrideIndex < ctx.Scene.PostProcessCameraOverrides.Length
                ? ctx.Scene.PostProcessCameraOverrides[overrideIndex]
                : null;
        bool hasCameraOverride = cameraOverride is { Enabled: true, Profile: not null } &&
            float.IsFinite(cameraOverride.Weight) && cameraOverride.Weight > 0f;
        PostProcessProfile? configuredBase = ctx.Scene.PostProcessProfile;
        if (configuredBase is null && ctx.Scene.PostProcessVolumes.Count == 0 && !hasCameraOverride)
        {
            return null;
        }

        PostProcessProfile baseProfile = configuredBase ?? _sceneBaseProfile;
        if (configuredBase is null)
        {
            baseProfile.DofFocusDistance = ctx.Renderer.Options.DofFocusDistance;
            baseProfile.DofFocalRange = ctx.Renderer.Options.DofFocalRange;
            baseProfile.DofMaxBlurRadius = ctx.Renderer.Options.DofMaxBlurRadius;
        }

        int scratchSlot = Math.Clamp(ctx.ViewIndex + 1, 0, _viewProfileScratch.Length - 1);
        PostProcessProfile destination = _viewProfileScratch[scratchSlot];
        Vector3 cameraPosition = ctx.ViewIndex >= 0 && ctx.ViewIndex < ctx.Scene.Views.Length
            ? ctx.Scene.Views[ctx.ViewIndex].Position
            : ctx.Scene.Camera.Position;
        PostProcessVolumeBlender.Evaluate(cameraPosition,
            CollectionsMarshal.AsSpan(ctx.Scene.PostProcessVolumes), baseProfile, destination);
        if (hasCameraOverride)
        {
            cameraOverride!.Profile!.BlendInto(destination, cameraOverride.Profile,
                Math.Clamp(cameraOverride.Weight, 0f, 1f));
        }
        return destination;
    }

    private static float FiniteClamp(float value, float fallback, float minimum, float maximum) =>
        float.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}
