using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Renders hair casters into a view-space linear-depth mask before opaque shading.</summary>
internal sealed class HairShadowPass : IRenderPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _mask;
    private RenderGraphResourceId _depth;

    /// <inheritdoc />
    public string Name => "HairShadowPass";
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Geometry;
    /// <inheritdoc />
    public int Order => -2;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _mask = builder.DeclareTransientTexture("HairShadowMask", new RhiTextureDesc(
            builder.RenderWidth, builder.RenderHeight, RhiFormat.R32_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "HairShadowMask"));
        _depth = builder.DeclareTransientTexture("HairShadowDepth", new RhiTextureDesc(
            builder.RenderWidth, builder.RenderHeight, RhiFormat.D24_UNorm_S8_UInt,
            RhiTextureUsage.DepthStencil, DebugName: "HairShadowDepth"));
        builder.UseTexture(_mask, RhiResourceState.RenderTarget);
        builder.UseTexture(_depth, RhiResourceState.DepthWrite);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        var cmd = ctx.CommandList;
        var mask = ctx.GetTexture(_mask);
        var depth = ctx.GetTexture(_depth);
        ReadOnlySpan<RhiTextureHandle> targets = [mask];
        cmd.SetRenderTargets(targets, depth);
        ctx.Renderer.Draws.BindMainLightingTextures(cmd, default, default, default);
        cmd.ClearDepthStencil(depth, 1f, 0);
        cmd.ClearRenderTarget(mask, new Color4(100000f, 0f, 0f, 0f));
        if (!ctx.Renderer.Draws.HasHairShadowCasters(ctx.Scene))
        {
            return;
        }

        uint w = ctx.RenderWidth;
        uint h = ctx.RenderHeight;
        if (ctx.Scene.ViewCount <= 0)
        {
            var view = RenderView.FromCamera(in ctx.Scene.Camera);
            cmd.SetViewport(new RhiViewport(0, 0, w, h));
            cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, 1u, shadowOnly: false, depthPrePass: true, hairShadowOnly: true);
            return;
        }
        for (int v = 0; v < System.Math.Min(ctx.Scene.ViewCount, RenderScene.MaxViews); v++)
        {
            ref readonly var view = ref ctx.Scene.Views[v];
            var vp = view.Viewport.Width > 0f && view.Viewport.Height > 0f
                ? view.Viewport : new RhiViewport(0, 0, w, h);
            cmd.SetViewport(in vp);
            cmd.SetScissor(new RhiScissorRect((int)vp.X, (int)vp.Y,
                (int)(vp.X + vp.Width), (int)(vp.Y + vp.Height)));
            ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, 1u << v,
                shadowOnly: false, depthPrePass: true, hairShadowOnly: true);
        }
    }
}
