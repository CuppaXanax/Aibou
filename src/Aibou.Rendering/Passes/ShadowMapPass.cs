using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders scene geometry into a directional shadow depth map during <see cref="RenderPassStage.Shadow"/>.
/// </summary>
internal sealed class ShadowMapPass(uint size) : IRenderPass
{
    private RenderGraphResourceId _shadowDepth;

    public string Name => "ShadowMapPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;

    public void Setup(RenderGraphBuilder builder)
    {
        _shadowDepth = builder.DeclareTransientTexture("ShadowMap", new RhiTextureDesc(
            size, size, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil, DebugName: "ShadowMap"));
        builder.UseTexture(_shadowDepth, RhiResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var depth = ctx.GetTexture(_shadowDepth);
        ctx.CommandList.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, depth);
        ctx.CommandList.ClearDepthStencil(depth);
        ctx.CommandList.SetViewport(new RhiViewport(0, 0, size, size));
        ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)size, (int)size));
        ctx.Renderer.ExecuteSceneDraws(ctx, shadowOnly: true);
    }
}
