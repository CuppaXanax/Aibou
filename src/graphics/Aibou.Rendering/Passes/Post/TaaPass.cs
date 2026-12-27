using System.Runtime.InteropServices;
using System.Numerics;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.Rendering.Shaders.Modules;
using Aibou.RHI;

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

    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _taaPipeline;
    private readonly HistoryState[] _history = new HistoryState[ScreenViewCollection.MaxViews + 1];
    private const int ResolveTargetCount = 2;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[ResolveTargetCount];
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
    internal void ResetHistory() => Array.Clear(_history);

    internal readonly record struct HistoryState(
        uint RenderWidth, uint RenderHeight, uint OutputWidth, uint OutputHeight,
        uint ResetVersion, ulong Frame, RHITextureHandle Texture)
    {
        internal bool CanReuse(in HistoryState previous, bool cameraReset) =>
            Texture.IsValid && Texture == previous.Texture &&
            RenderWidth == previous.RenderWidth && RenderHeight == previous.RenderHeight &&
            OutputWidth == previous.OutputWidth && OutputHeight == previous.OutputHeight &&
            IsHistoryContinuous(!cameraReset, previous.ResetVersion, ResetVersion, previous.Frame, Frame);
    }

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
            new RHITextureDesc(outW, outH, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "TaaColorDepth"));
        _resolved = builder.DeclareTransientTexture("TaaHistory",
            new RHITextureDesc(outW, outH, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "TaaHistory"));

        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        builder.UseTexture(_previousHistory, RHIResourceState.ShaderResource);
        builder.UseTexture(_motionVectors, RHIResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RHIResourceState.ShaderResource);
        builder.UseTexture(_currentHistory, RHIResourceState.RenderTarget);
        builder.UseTexture(_resolved, RHIResourceState.RenderTarget);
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
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var oldPipeline = _taaPipeline;
        var (vs, ps) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.Taa, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _taaPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float, RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Fullscreen,
            VertexEntryPoint = "TaaVS",
            PixelEntryPoint = "TaaPS",
            DebugName = "TaaResolvePSO"
        });
        if (oldPipeline.IsValid)
        {
            device.DestroyPipeline(oldPipeline);
        }

        ResetHistory();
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
        RHITextureHandle source,
        RHITextureHandle previousHistory,
        RHITextureHandle motionVectors,
        RHITextureHandle normalDepth,
        RHITextureHandle target)
    {
        uint inW = ctx.RenderWidth;
        uint inH = ctx.RenderHeight;
        uint outW = ctx.PostWidth;
        uint outH = ctx.PostHeight;
        int historySlot = ctx.ViewIndex + 1;
        var state = new HistoryState(inW, inH, outW, outH, ctx.Scene.MotionHistoryResetVersion,
            ctx.FrameIndex, previousHistory);
        bool historyContinuous = state.CanReuse(_history[historySlot], ctx.Scene.Camera.HistorySeededThisUpdate);

        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        _mrtScratch[1] = ctx.GetTexture(_resolved);
        cmd.SetRenderTargets(_mrtScratch);
        cmd.SetViewport(new RHIViewport(0, 0, outW, outH));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)outW, (int)outH));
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
            ColorTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index,
            HistoryTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(previousHistory).Index,
            MotionTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(motionVectors).Index,
            DepthTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(normalDepth).Index,
            HistoryWeight = Math.Clamp(taaProfile?.TaaHistoryWeight ?? ctx.Renderer.Options.TaaHistoryWeight, 0f, 0.97f),
            Sharpening = Math.Clamp(taaProfile?.TaaSharpening ?? ctx.Renderer.Options.TaaSharpening, 0f, 1f),
            JitterDeltaX = jitterDelta.X,
            JitterDeltaY = jitterDelta.Y,
            InvColorWidth = 1.0f / System.Math.Max(1u, inW),
            InvColorHeight = 1.0f / System.Math.Max(1u, inH),
            InvOutputWidth = 1.0f / System.Math.Max(1u, outW),
            InvOutputHeight = 1.0f / System.Math.Max(1u, outH),
            HistoryValid = historyContinuous ? 1.0f : 0.0f,
            JitterX = ctx.Scene.Camera.JitterOffset.X,
            JitterY = ctx.Scene.Camera.JitterOffset.Y,
            DepthRejectionThreshold = 0.025f
        };
        MemoryMarshal.Cast<TaaRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 16));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
        _history[historySlot] = state with { Texture = target };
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
