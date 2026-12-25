using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Populates a linear depth texture and scene depth buffer ahead of the opaque pass.</summary>
internal sealed class DepthPrePass : IRenderPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _depth;
    private RenderGraphResourceId _copy;
    private RenderGraphResourceId _depthNoHair;
    private RenderGraphResourceId _copyNoHair;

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
            builder.RenderWidth, builder.RenderHeight, RhiFormat.D24_UNorm_S8_UInt,
            RhiTextureUsage.DepthStencil, DebugName: "SceneDepth"));
        _copy = builder.DeclareTransientTexture("SceneDepthCopy", new RhiTextureDesc(
            builder.RenderWidth, builder.RenderHeight, RhiFormat.R32_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "SceneDepthCopy"));
        _depthNoHair = builder.DeclareTransientTexture("SceneDepthNoHairStencil", new RhiTextureDesc(
            builder.RenderWidth, builder.RenderHeight, RhiFormat.D24_UNorm_S8_UInt,
            RhiTextureUsage.DepthStencil, DebugName: "SceneDepthNoHairStencil"));
        _copyNoHair = builder.DeclareTransientTexture("SceneDepthNoHair", new RhiTextureDesc(
            builder.RenderWidth, builder.RenderHeight, RhiFormat.R32_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "SceneDepthNoHair"));
        builder.UseTexture(_depth, RhiResourceState.DepthWrite);
        builder.UseTexture(_copy, RhiResourceState.RenderTarget);
        builder.UseTexture(_depthNoHair, RhiResourceState.DepthWrite);
        builder.UseTexture(_copyNoHair, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        var cmd = ctx.CommandList;
        ctx.Renderer.Draws.BindMainLightingTextures(cmd, default, default, default);
        var depth = ctx.GetTexture(_depth);
        var copy = ctx.GetTexture(_copy);
        var depthNoHair = ctx.GetTexture(_depthNoHair);
        var copyNoHair = ctx.GetTexture(_copyNoHair);
        bool hasEyeOverlay = ctx.Renderer.Draws.HasVisibleEyesThroughHairOverlay(ctx.Scene);
        ReadOnlySpan<RhiTextureHandle> noHairTargets = [copyNoHair];
        cmd.SetRenderTargets(noHairTargets, depthNoHair);
        cmd.ClearDepthStencil(depthNoHair, 1.0f, 0);
        cmd.ClearRenderTarget(copyNoHair, new Color4(100000f, 0f, 0f, 0f));
        if (!ctx.Scene.PreserveMainDepthStencil)
        {
            cmd.SetRenderTargets(noHairTargets, depth);
            cmd.ClearDepthStencil(depth, 1.0f, 0);
        }

        if (hasEyeOverlay)
        {
            cmd.SetRenderTargets(noHairTargets, depth);
            DrawViews(ctx, excludeHair: true);

            Span<RhiResourceBarrier> barriers = stackalloc RhiResourceBarrier[2];
            barriers[0] = RhiResourceBarrier.Transition(copyNoHair, RhiResourceState.RenderTarget, RhiResourceState.CopySource);
            barriers[1] = RhiResourceBarrier.Transition(copy, RhiResourceState.RenderTarget, RhiResourceState.CopyDest);
            cmd.ResourceBarrier(barriers);
            cmd.CopyTexture(copy, copyNoHair);
            barriers[0] = RhiResourceBarrier.Transition(copyNoHair, RhiResourceState.CopySource, RhiResourceState.RenderTarget);
            barriers[1] = RhiResourceBarrier.Transition(copy, RhiResourceState.CopyDest, RhiResourceState.RenderTarget);
            cmd.ResourceBarrier(barriers);
        }

        ReadOnlySpan<RhiTextureHandle> targets = [copy];
        cmd.SetRenderTargets(targets, depth);
        if (!hasEyeOverlay)
        {
            cmd.ClearRenderTarget(copy, new Color4(100000f, 0f, 0f, 0f));
        }

        DrawViews(ctx, excludeHair: false, hairOnly: hasEyeOverlay);
        ctx.Renderer.Draws.BuildSceneDepthPyramid(cmd, copy, ctx.RenderWidth, ctx.RenderHeight, ctx.Scene);
    }

    private static void DrawViews(RenderGraphContext ctx, bool excludeHair, bool hairOnly = false)
    {
        var cmd = ctx.CommandList;
        uint w = ctx.RenderWidth;
        uint h = ctx.RenderHeight;
        if (ctx.Scene.ViewCount <= 0)
        {
            var view = RenderView.FromCamera(in ctx.Scene.Camera);
            cmd.SetViewport(new RhiViewport(0, 0, w, h));
            cmd.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, 1u, shadowOnly: false, depthPrePass: true,
                excludeHairDepth: excludeHair, hairOnly: hairOnly);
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
            ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, 1u << v, shadowOnly: false, depthPrePass: true,
                excludeHairDepth: excludeHair, hairOnly: hairOnly);
        }
    }
}
