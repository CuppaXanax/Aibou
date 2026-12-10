using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders lit scene geometry into an HDR linear color target and a screen-space motion-vector target during <see cref="RenderPassStage.Geometry"/>.
/// </summary>
internal sealed class MainGeometryPass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _motionVectors;
    private RenderGraphResourceId _sceneDepth;

    public string Name => "MainGeometryPass";
    public RenderPassStage Stage => RenderPassStage.Geometry;

    public void Setup(RenderGraphBuilder builder)
    {
        uint width = options.Width;
        uint height = options.Height;
        _hdrColor = builder.DeclareTransientTexture("HdrColor", new RhiTextureDesc(
            width, height, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "HdrColor"));
        _motionVectors = builder.DeclareTransientTexture("MotionVectors", new RhiTextureDesc(
            width, height, RhiFormat.R16G16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "MotionVectors"));
        _sceneDepth = builder.DeclareTransientTexture("SceneDepth", new RhiTextureDesc(
            width, height, RhiFormat.D24_UNorm_S8_UInt, RhiTextureUsage.DepthStencil, DebugName: "SceneDepth"));

        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
        builder.UseTexture(_motionVectors, RhiResourceState.RenderTarget);
        builder.UseTexture(_sceneDepth, RhiResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var hdr = ctx.GetTexture(_hdrColor);
        var mv = ctx.GetTexture(_motionVectors);
        var depth = ctx.GetTexture(_sceneDepth);
        uint w = ctx.Renderer.Options.Width;
        uint h = ctx.Renderer.Options.Height;

        ctx.Renderer.SetMainRenderTargets(ctx.CommandList, hdr, mv, depth);
        ctx.CommandList.ClearRenderTarget(hdr, Color4.CornflowerBlue);
        ctx.CommandList.ClearRenderTarget(mv, Color4.Transparent);
        if (!ctx.Scene.PreserveMainDepthStencil)
        {
            ctx.CommandList.ClearDepthStencil(depth, 1.0f, 0);
        }

        if (ctx.Scene.ViewCount <= 0)
        {
            var defaultView = RenderView.FromCamera(in ctx.Scene.Camera);
            ctx.CommandList.SetViewport(new RhiViewport(0, 0, w, h));
            ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.ExecuteViewDraws(ctx, in defaultView, viewBit: 1u, shadowOnly: false);
            return;
        }

        int viewCount = System.Math.Min(ctx.Scene.ViewCount, RenderScene.MaxViews);
        for (int v = 0; v < viewCount; v++)
        {
            ref readonly var view = ref ctx.Scene.Views[v];
            var vp = view.Viewport.Width > 0f && view.Viewport.Height > 0f
                ? view.Viewport
                : new RhiViewport(0, 0, w, h);
            var scissor = new RhiScissorRect(
                (int)vp.X,
                (int)vp.Y,
                (int)(vp.X + vp.Width),
                (int)(vp.Y + vp.Height));

            ctx.CommandList.SetViewport(in vp);
            ctx.CommandList.SetScissor(in scissor);
            ctx.Renderer.ExecuteViewDraws(ctx, in view, viewBit: 1u << v, shadowOnly: false);
        }
    }
}
