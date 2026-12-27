using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>Adds bright HDR history glow before tone mapping and display-space quantization.</summary>
internal sealed class RetroPostPass(RenderScene scene) : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _source;
    private RenderGraphResourceId _current;
    private RenderGraphResourceId _previous;
    private RenderGraphResourceId _glow;

    /// <summary>The graph pass name.</summary>
    public string Name => "RetroPostPass";
    /// <summary>The post-process stage.</summary>
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    /// <summary>Runs after bloom and before tone mapping.</summary>
    public int Order => -10;

    /// <summary>Declares the full-resolution HDR source and persistent ping-pong targets.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _source = PostProcessPass.FindHdrColor(builder, includeRetro: false);
        (_current, _previous) = builder.DeclareHistoryTexture("RetroColor",
            new RHITextureDesc(builder.RenderWidth, builder.RenderHeight, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.CopyDst | RHITextureUsage.ShaderResource, DebugName: "RetroColor"));
        _glow = builder.DeclareTransientTexture("RetroGlow",
            new RHITextureDesc(builder.RenderWidth, builder.RenderHeight, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "RetroGlow"));
        if (!scene.RetroFeedbackRecursive)
        {
            builder.CopyTexture(_source, _current);
        }

        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        builder.UseTexture(_previous, RHIResourceState.ShaderResource);
        builder.UseTexture(_glow, RHIResourceState.RenderTarget);
    }

    /// <summary>Writes the pre-quantized HDR history frame and applies the optional glow.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteRetroPost(ctx, ctx.GetTexture(_source), ctx.GetTexture(_previous),
            ctx.GetTexture(_glow));
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _retroPostPipeline;
    private readonly bool[] _retroHistoryValid = new bool[ScreenViewCollection.MaxViews + 1];
    internal void ResetHistory() => Array.Clear(_retroHistoryValid);
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_retroPostPipeline = _retroPostPipeline;
        var (retroVs, retroPs) = RendererBuiltInShaderRequests.CompileEffect(
            RendererPassPlan.RendererPassFlags.RetroPost, device.ShaderTarget, compiler, renderer.ShaderLibrary?.SourceProvider);
        _retroPostPipeline = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = retroVs.Bytecode,
            PixelShaderBytecode = retroPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R16G16B16A16_Float],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "RetroVS",
            PixelEntryPoint = "RetroPS",
            DebugName = "RetroPostPSO"
        });
        if (old_retroPostPipeline.IsValid)
        {
            device.DestroyPipeline(old_retroPostPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_retroPostPipeline.IsValid)
        {
            device.DestroyPipeline(_retroPostPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecuteRetroPost(RenderGraphContext ctx, RHITextureHandle source, RHITextureHandle previous,
        RHITextureHandle target)
    {
        int historySlot = ctx.ViewIndex + 1;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, ctx.RenderWidth, ctx.RenderHeight));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)ctx.RenderWidth, (int)ctx.RenderHeight));
        cmd.SetPipeline(_retroPostPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, previous);
        var rc = new RetroPostRootConstants
        {
            SceneTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index,
            HistoryTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(previous).Index,
            DitherLevels = ctx.Scene.RetroFeedbackThreshold,
            FeedbackStrength = _retroHistoryValid[historySlot] ? Math.Clamp(ctx.Scene.RetroFeedbackStrength, 0f,
                ctx.Scene.RetroFeedbackRecursive ? 0.90f : 0.95f) : 0f,
            FrameIndex = (uint)ctx.FrameIndex
        };
        MemoryMarshal.Cast<RetroPostRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1))
            .CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 8));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
        _retroHistoryValid[historySlot] = true;
    }

}
