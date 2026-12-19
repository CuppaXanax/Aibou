using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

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
            new RhiTextureDesc(builder.RenderWidth, builder.RenderHeight, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.CopyDst | RhiTextureUsage.ShaderResource, DebugName: "RetroColor"));
        _glow = builder.DeclareTransientTexture("RetroGlow",
            new RhiTextureDesc(builder.RenderWidth, builder.RenderHeight, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RetroGlow"));
        if (!scene.RetroFeedbackRecursive)
        {
            builder.CopyTexture(_source, _current);
        }

        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_previous, RhiResourceState.ShaderResource);
        builder.UseTexture(_glow, RhiResourceState.RenderTarget);
    }

    /// <summary>Writes the pre-quantized HDR history frame and applies the optional glow.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ExecuteRetroPost(ctx, ctx.GetTexture(_source), ctx.GetTexture(_previous),
            ctx.GetTexture(_glow));
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _retroPostPipeline;
    private readonly bool[] _retroHistoryValid = new bool[ScreenViewCollection.MaxViews + 1];
    internal void ResetHistory() => Array.Clear(_retroHistoryValid);
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[40];

    public void Initialize(RendererSubsystem renderer, string? customPostHlsl = null)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        _pipelineDevice = device;
        var old_retroPostPipeline = _retroPostPipeline;
        string retroSource = renderer.ShaderLibrary!.SourceProvider.TryReadSource("Hlsl/Passes/RetroPost.hlsl", out string retroHlsl)
            ? retroHlsl : throw new InvalidOperationException("The generated RetroPost shader is missing.");
        var retroVs = compiler.Compile(new ShaderCompileRequest("AibouRetroPostVS", BuiltInShaders.SelectSource(device, retroSource, global::Aibou.Rendering.Shaders.BuiltIn.RetroPostShader.Wgsl), "RetroVS", ShaderStage.Vertex));
        var retroPs = compiler.Compile(new ShaderCompileRequest("AibouRetroPostPS", BuiltInShaders.SelectSource(device, retroSource, global::Aibou.Rendering.Shaders.BuiltIn.RetroPostShader.Wgsl), "RetroPS", ShaderStage.Pixel));
        _retroPostPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = retroVs.Bytecode,
            PixelShaderBytecode = retroPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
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

    internal void ExecuteRetroPost(RenderGraphContext ctx, RhiTextureHandle source, RhiTextureHandle previous,
        RhiTextureHandle target)
    {
        int historySlot = ctx.ViewIndex + 1;
        var cmd = ctx.CommandList;
        _mrtScratch[0] = target;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, ctx.RenderWidth, ctx.RenderHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)ctx.RenderWidth, (int)ctx.RenderHeight));
        cmd.SetPipeline(_retroPostPipeline);
        cmd.SetTexture(0, source);
        cmd.SetTexture(1, previous);
        var rc = new RetroPostRootConstants
        {
            SceneTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(source).Index,
            HistoryTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(previous).Index,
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
