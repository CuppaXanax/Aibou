using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders scene geometry into a 2x2 directional cascaded shadow map atlas during <see cref="RenderPassStage.Shadow"/>.
/// </summary>
internal sealed class ShadowMapPass(uint cascadeSize) : IRenderPass
{
    private RenderGraphResourceId _shadowDepth;

    public string Name => "ShadowMapPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 0;

    public void Setup(RenderGraphBuilder builder)
    {
        uint tile = System.Math.Max(64u, cascadeSize);
        uint atlas = tile * 2u;
        _shadowDepth = builder.DeclareTransientTexture("ShadowMap", new RhiTextureDesc(
            atlas,
            atlas,
            RhiFormat.D32_Float,
            RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource,
            DebugName: "ShadowMap"));
        builder.UseTexture(_shadowDepth, RhiResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var depth = ctx.GetTexture(_shadowDepth);
        uint tile = System.Math.Max(64u, cascadeSize);
        ctx.Renderer.ExecuteShadowCascadeDraws(ctx, depth, tile);
    }
}
