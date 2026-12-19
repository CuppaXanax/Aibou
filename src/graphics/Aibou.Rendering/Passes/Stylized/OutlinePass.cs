using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Draws opt-in inverted hull silhouettes after opaque geometry.</summary>
internal sealed class OutlinePass : IRenderPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _motionVectors;
    private RenderGraphResourceId _indirectColor;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _sceneDepth;
    private RenderGraphResourceId _shadowMap;

    /// <summary>The render graph pass name.</summary>
    public string Name => "OutlinePass";

    /// <summary>The geometry stage.</summary>
    public RenderPassStage Stage => RenderPassStage.Geometry;

    /// <summary>Executes after the main geometry pass.</summary>
    public int Order => 5;

    /// <summary>Declares HDR and depth targets.</summary>
    /// <param name="builder">The graph builder.</param>
    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture("HdrColor");
        _motionVectors = builder.FindTexture("MotionVectors");
        _indirectColor = builder.FindTexture("IndirectColor");
        _normalDepth = builder.FindTexture("NormalDepth");
        _sceneDepth = builder.FindTexture("SceneDepth");
        _shadowMap = builder.FindTexture("ShadowMap");
        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
        builder.UseTexture(_motionVectors, RhiResourceState.RenderTarget);
        builder.UseTexture(_indirectColor, RhiResourceState.RenderTarget);
        builder.UseTexture(_normalDepth, RhiResourceState.RenderTarget);
        builder.UseTexture(_sceneDepth, RhiResourceState.DepthWrite);
        builder.UseTexture(_shadowMap, RhiResourceState.ShaderResource);
    }

    /// <summary>Draws opted-in opaque meshes into the HDR target.</summary>
    /// <param name="ctx">The graph context.</param>
    public void Execute(RenderGraphContext ctx)
    {
        if (!ctx.Renderer.Draws.HasOutlines(ctx.Scene))
        {
            return;
        }

        ctx.Renderer.Draws.ExecuteOutlineDraws(ctx, ctx.GetTexture(_hdrColor), ctx.GetTexture(_motionVectors),
            ctx.GetTexture(_indirectColor), ctx.GetTexture(_normalDepth), ctx.GetTexture(_sceneDepth));
    }
}
