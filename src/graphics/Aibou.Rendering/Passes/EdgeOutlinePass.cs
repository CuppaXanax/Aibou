using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Composites opt-in screen-space normal-depth outlines after indirect lighting.</summary>
internal sealed class EdgeOutlinePass : IRenderPass
{
    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _normalDepth;

    /// <summary>The graph pass name.</summary>
    public string Name => "EdgeOutlinePass";

    /// <summary>The lighting stage.</summary>
    public RenderPassStage Stage => RenderPassStage.Lighting;

    /// <summary>Runs after the indirect lighting composite.</summary>
    public int Order => 25;

    /// <summary>Declares the normal-depth input and HDR target.</summary>
    /// <param name="builder">The graph builder.</param>
    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture("HdrColor");
        _normalDepth = builder.FindTexture("NormalDepth");
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
    }

    /// <summary>Composites ink when screen-space outlines are enabled.</summary>
    /// <param name="ctx">The graph context.</param>
    public void Execute(RenderGraphContext ctx)
    {
        if (ctx.Renderer.Options.EnableScreenSpaceOutlines || ctx.Scene.ScreenSpaceOutlineStrength > 0.0f)
            ctx.Renderer.ExecuteEdgeOutlines(ctx, ctx.GetTexture(_hdrColor), ctx.GetTexture(_normalDepth));
    }
}
