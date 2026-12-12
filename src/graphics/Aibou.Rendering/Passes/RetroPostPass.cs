using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Adds bright HDR history glow before tone mapping and display-space quantization.</summary>
internal sealed class RetroPostPass(RendererOptions options, RenderScene scene) : IRenderPass
{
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
        _source = builder.FindTexture("HdrColor");
        (_current, _previous) = builder.DeclareHistoryTexture("RetroColor",
            new RhiTextureDesc(options.RenderWidth, options.RenderHeight, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.CopyDst | RhiTextureUsage.ShaderResource, DebugName: "RetroColor"));
        _glow = builder.DeclareTransientTexture("RetroGlow",
            new RhiTextureDesc(options.RenderWidth, options.RenderHeight, RhiFormat.R16G16B16A16_Float,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RetroGlow"));
        if (!scene.RetroFeedbackRecursive)
            builder.CopyTexture(_source, _current);
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_previous, RhiResourceState.ShaderResource);
        builder.UseTexture(_glow, RhiResourceState.RenderTarget);
    }

    /// <summary>Writes the pre-quantized HDR history frame and applies the optional glow.</summary>
    public void Execute(RenderGraphContext ctx) =>
        ctx.Renderer.ExecuteRetroPost(ctx, ctx.GetTexture(_source), ctx.GetTexture(_previous),
            ctx.GetTexture(_glow));
}
