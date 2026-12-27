using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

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
        _depth = builder.DeclareTransientTexture("SceneDepth", new RHITextureDesc(
            builder.RenderWidth, builder.RenderHeight, RHIFormat.D24_UNorm_S8_UInt,
            RHITextureUsage.DepthStencil, DebugName: "SceneDepth"));
        _copy = builder.DeclareTransientTexture("SceneDepthCopy", new RHITextureDesc(
            builder.RenderWidth, builder.RenderHeight, RHIFormat.R32_Float,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "SceneDepthCopy"));
        _depthNoHair = builder.DeclareTransientTexture("SceneDepthNoHairStencil", new RHITextureDesc(
            builder.RenderWidth, builder.RenderHeight, RHIFormat.D24_UNorm_S8_UInt,
            RHITextureUsage.DepthStencil, DebugName: "SceneDepthNoHairStencil"));
        _copyNoHair = builder.DeclareTransientTexture("SceneDepthNoHair", new RHITextureDesc(
            builder.RenderWidth, builder.RenderHeight, RHIFormat.R32_Float,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "SceneDepthNoHair"));
        builder.UseTexture(_depth, RHIResourceState.DepthWrite);
        builder.UseTexture(_copy, RHIResourceState.RenderTarget);
        builder.UseTexture(_depthNoHair, RHIResourceState.DepthWrite);
        builder.UseTexture(_copyNoHair, RHIResourceState.RenderTarget);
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
        ReadOnlySpan<RHITextureHandle> noHairTargets = [copyNoHair];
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

            Span<RHIResourceBarrier> barriers = stackalloc RHIResourceBarrier[2];
            barriers[0] = RHIResourceBarrier.Transition(copyNoHair, RHIResourceState.RenderTarget, RHIResourceState.CopySource);
            barriers[1] = RHIResourceBarrier.Transition(copy, RHIResourceState.RenderTarget, RHIResourceState.CopyDest);
            cmd.ResourceBarrier(barriers);
            cmd.CopyTexture(copy, copyNoHair);
            barriers[0] = RHIResourceBarrier.Transition(copyNoHair, RHIResourceState.CopySource, RHIResourceState.RenderTarget);
            barriers[1] = RHIResourceBarrier.Transition(copy, RHIResourceState.CopyDest, RHIResourceState.RenderTarget);
            cmd.ResourceBarrier(barriers);
        }

        ReadOnlySpan<RHITextureHandle> targets = [copy];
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
            cmd.SetViewport(new RHIViewport(0, 0, w, h));
            cmd.SetScissor(new RHIScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, 1u, shadowOnly: false, depthPrePass: true,
                excludeHairDepth: excludeHair, hairOnly: hairOnly);
            return;
        }
        for (int v = 0; v < System.Math.Min(ctx.Scene.ViewCount, RenderScene.MaxViews); v++)
        {
            ref readonly var view = ref ctx.Scene.Views[v];
            var vp = view.Viewport.Width > 0f && view.Viewport.Height > 0f
                ? view.Viewport : new RHIViewport(0, 0, w, h);
            cmd.SetViewport(in vp);
            cmd.SetScissor(new RHIScissorRect((int)vp.X, (int)vp.Y,
                (int)(vp.X + vp.Width), (int)(vp.Y + vp.Height)));
            ctx.Renderer.Draws.ExecuteViewDraws(ctx, in view, 1u << v, shadowOnly: false, depthPrePass: true,
                excludeHairDepth: excludeHair, hairOnly: hairOnly);
        }
    }
}
