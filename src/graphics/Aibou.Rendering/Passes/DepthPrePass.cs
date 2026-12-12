using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Populates a linear depth texture and scene depth buffer ahead of the opaque pass.</summary>
internal sealed class DepthPrePass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _depth;
    private RenderGraphResourceId _copy;

    /// <inheritdoc />
    public string Name => "DepthPrePass";
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Geometry;
    /// <inheritdoc />
    public int Order => -1;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _depth = builder.DeclareTransientTexture("SceneDepth", new RhiTextureDesc(
            options.RenderWidth, options.RenderHeight, RhiFormat.D24_UNorm_S8_UInt,
            RhiTextureUsage.DepthStencil, DebugName: "SceneDepth"));
        _copy = builder.DeclareTransientTexture("SceneDepthCopy", new RhiTextureDesc(
            options.RenderWidth, options.RenderHeight, RhiFormat.R32_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "SceneDepthCopy"));
        builder.UseTexture(_depth, RhiResourceState.DepthWrite);
        builder.UseTexture(_copy, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        var cmd = ctx.CommandList;
        var depth = ctx.GetTexture(_depth);
        var copy = ctx.GetTexture(_copy);
        ReadOnlySpan<RhiTextureHandle> targets = [copy];
        cmd.SetRenderTargets(targets, depth);
        ctx.Renderer.BindMainLightingTextures(cmd, default, default, default);
        if (!ctx.Scene.PreserveMainDepthStencil)
            cmd.ClearDepthStencil(depth, 1.0f, 0);
        cmd.ClearRenderTarget(copy, new Color4(100000f, 0f, 0f, 0f));
        uint w = options.RenderWidth;
        uint h = options.RenderHeight;
        if (ctx.Scene.ViewCount <= 0)
        {
            var view = RenderView.FromCamera(in ctx.Scene.Camera);
            cmd.SetViewport(new RhiViewport(0, 0, w, h));
            cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.ExecuteViewDraws(ctx, in view, 1u, shadowOnly: false, depthPrePass: true);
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
            ctx.Renderer.ExecuteViewDraws(ctx, in view, 1u << v, shadowOnly: false, depthPrePass: true);
        }
    }
}
