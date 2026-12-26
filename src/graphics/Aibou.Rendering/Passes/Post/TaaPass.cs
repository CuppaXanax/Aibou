using System.Runtime.InteropServices;
using System.Numerics;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Resolves temporal anti-aliasing and optional temporal upscaling in HDR using ping-pong history textures,
/// 3x3 closest-depth velocity dilation, Catmull-Rom reprojection, and YCoCg variance clipping.
/// </summary>
internal sealed class TaaPass : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _motionVectors;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _currentHistory;
    private RenderGraphResourceId _previousHistory;
    private RenderGraphResourceId _resolved;

    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _taaPipeline;
    private readonly bool[] _historyValid = new bool[ScreenViewCollection.MaxViews + 1];
    private readonly uint[] _lastWidths = new uint[ScreenViewCollection.MaxViews + 1];
    private readonly uint[] _lastHeights = new uint[ScreenViewCollection.MaxViews + 1];
    private readonly uint[] _lastResetVersions = new uint[ScreenViewCollection.MaxViews + 1];
    private readonly ulong[] _lastFrameIndices = new ulong[ScreenViewCollection.MaxViews + 1];
    private const int ResolveTargetCount = 2;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[ResolveTargetCount];
    private readonly uint[] _rootConstScratch = new uint[16];
    private readonly PostProcessProfile _sceneBaseProfile = new("Scene TAA");
    private readonly PostProcessProfile _viewProfileScratch = new("View TAA");

    /// <summary>The graph pass name.</summary>
    public string Name => "TaaPass";

    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;

    /// <summary>Runs after screen-space reflections and before depth of field and bloom.</summary>
    public int Order => -50;

    /// <summary>Invalidates temporal history after a resize or camera cut.</summary>
    internal void ResetHistory() => Array.Clear(_historyValid);

    internal static bool IsHistoryContinuous(
        bool historyValid,
        uint previousResetVersion,
        uint currentResetVersion,
        ulong previousFrame,
        ulong currentFrame) =>
        historyValid
        && previousResetVersion == currentResetVersion
        && currentFrame > 0
        && previousFrame == currentFrame - 1;

    /// <summary>Declares the HDR input, motion/depth inputs, and ping-pong TAA history targets.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("CustomPostBeforeTemporal");
        if (!_source.IsValid)
        {
            _source = builder.FindTexture("SsrColor");
        }

        if (!_source.IsValid)
        {
            _source = builder.FindTexture("HdrColor");
        }

        _motionVectors = builder.FindTexture("MotionVectors");
        _normalDepth = builder.FindTexture("NormalDepth");

        uint outW = builder.PostWidth;
        uint outH = builder.PostHeight;
        (_currentHistory, _previousHistory) = builder.DeclareHistoryTexture("TaaColorDepth",
            new RhiTextureDesc(outW, outH, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "TaaColorDepth"));
        _resolved = builder.DeclareTransientTexture("TaaHistory",
            new RhiTextureDesc(outW, outH, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "TaaHistory"));

        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_previousHistory, RhiResourceState.ShaderResource);
        builder.UseTexture(_motionVectors, RhiResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_currentHistory, RhiResourceState.RenderTarget);
        builder.UseTexture(_resolved, RhiResourceState.RenderTarget);
    }

    /// <summary>Executes the TAA resolve into the current ping-pong history target.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteTaa(ctx,
            ctx.GetTexture(_source),
            ctx.GetTexture(_previousHistory),
            ctx.GetTexture(_motionVectors),
            ctx.GetTexture(_normalDepth),
            ctx.GetTexture(_currentHistory));

    /// <inheritdoc />
    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var oldPipeline = _taaPipeline;
        var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.Taa, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _taaPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float, RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Fullscreen,
            VertexEntryPoint = "TaaVS",
            PixelEntryPoint = "TaaPS",
            DebugName = "TaaResolvePSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }

        Array.Clear(_historyValid);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_taaPipeline.IsValid)
        {
            device.DestroyPipeline(_taaPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteTaa(
        RenderGraphContext ctx,
        RhiTextureHandle source,
        RhiTextureHandle previousHistory,
        RhiTextureHandle motionVectors,
        RhiTextureHandle normalDepth,
        RhiTextureHandle target)
    {
        uint inW = ctx.RenderWidth;
        uint inH = ctx.RenderHeight;
        uint outW = ctx.PostWidth;
        uint outH = ctx.PostHeight;
        int historySlot = ctx.ViewIndex + 1;
        bool historyContinuous = IsHistoryContinuous(
            _historyValid[historySlot],
            _lastResetVersions[historySlot],
            ctx.Scene.MotionHistoryResetVersion,
            _lastFrameIndices[historySlot],
            ctx.FrameIndex);
        if (_lastWidths[historySlot] != outW || _lastHeights[historySlot] != outH)
        {
            _lastWidths[historySlot] = outW;
            _lastHeights[historySlot] = outH;
            historyContinuous = false;
        }
        _historyValid[historySlot] = historyContinuous;
        _lastResetVersions[historySlot] = ctx.Scene.MotionHistoryResetVersion;
        _lastFrameIndices[historySlot] = ctx.FrameIndex;

        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        _mrtScratch[1] = ctx.GetTexture(_resolved);
        cmd.SetRenderTargets(_mrtScratch);
        cmd.SetViewport(new RhiViewport(0, 0, outW, outH));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)outW, (int)outH));
        cmd.SetPipeline(_taaPipeline);
        cmd.SetConstantBuffer(RootSlots.LightingCb, ctx.Renderer.LightingConstantBuffer, ctx.Renderer.LightingConstantBufferOffset);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, previousHistory);
        cmd.SetTexture(2, motionVectors);
        cmd.SetTexture(3, normalDepth);

        PostProcessProfile? taaProfile = ResolveTaaProfile(ctx);
        var jitterDelta = ctx.Scene.Camera.JitterOffset - ctx.Scene.Camera.PreviousJitterOffset;
        var rc = new TaaRootConstants
        {
            ColorTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index,
            HistoryTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(previousHistory).Index,
            MotionTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(motionVectors).Index,
            DepthTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(normalDepth).Index,
            HistoryWeight = Math.Clamp(taaProfile?.TaaHistoryWeight ?? ctx.Renderer.Options.TaaHistoryWeight, 0f, 0.97f),
            Sharpening = Math.Clamp(taaProfile?.TaaSharpening ?? ctx.Renderer.Options.TaaSharpening, 0f, 1f),
            JitterDeltaX = jitterDelta.X,
            JitterDeltaY = jitterDelta.Y,
            InvColorWidth = 1.0f / System.Math.Max(1u, inW),
            InvColorHeight = 1.0f / System.Math.Max(1u, inH),
            InvOutputWidth = 1.0f / System.Math.Max(1u, outW),
            InvOutputHeight = 1.0f / System.Math.Max(1u, outH),
            HistoryValid = _historyValid[historySlot] ? 1.0f : 0.0f,
            ReactiveScale = 4.0f,
            AnimatedEdgeScale = 0.08f,
            DepthRejectionThreshold = 0.025f
        };
        MemoryMarshal.Cast<TaaRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 16));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
        _historyValid[historySlot] = true;
    }

    private PostProcessProfile? ResolveTaaProfile(RenderGraphContext ctx)
    {
        int overrideIndex = ctx.ViewIndex + 1;
        PostProcessCameraOverride? cameraOverride = overrideIndex >= 0 &&
            overrideIndex < ctx.Scene.PostProcessCameraOverrides.Length
                ? ctx.Scene.PostProcessCameraOverrides[overrideIndex]
                : null;
        bool hasOverride = cameraOverride is { Enabled: true, Profile: not null } &&
            float.IsFinite(cameraOverride.Weight) && cameraOverride.Weight > 0f;
        PostProcessProfile? configuredBase = ctx.Scene.PostProcessProfile;
        if (configuredBase is null && ctx.Scene.PostProcessVolumes.Count == 0 && !hasOverride)
        {
            return null;
        }

        PostProcessProfile baseProfile = configuredBase ?? _sceneBaseProfile;
        if (configuredBase is null)
        {
            baseProfile.TaaHistoryWeight = ctx.Renderer.Options.TaaHistoryWeight;
            baseProfile.TaaSharpening = ctx.Renderer.Options.TaaSharpening;
        }

        Vector3 cameraPosition = ctx.ViewIndex >= 0 && ctx.ViewIndex < ctx.Scene.Views.Length
            ? ctx.Scene.Views[ctx.ViewIndex].Position
            : ctx.Scene.Camera.Position;
        PostProcessVolumeBlender.Evaluate(cameraPosition,
            CollectionsMarshal.AsSpan(ctx.Scene.PostProcessVolumes), baseProfile, _viewProfileScratch);
        if (hasOverride)
        {
            cameraOverride!.Profile!.BlendInto(_viewProfileScratch, cameraOverride.Profile,
                Math.Clamp(cameraOverride.Weight, 0f, 1f));
        }

        return _viewProfileScratch;
    }
}
