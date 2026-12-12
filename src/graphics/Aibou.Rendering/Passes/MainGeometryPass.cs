using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders lit scene geometry into four render targets (direct HDR color, motion vectors, indirect lighting, and world normal/linear depth) and draws the physical sky background during <see cref="RenderPassStage.Geometry"/>.
/// </summary>
internal sealed class MainGeometryPass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _motionVectors;
    private RenderGraphResourceId _indirectColor;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _sceneDepth;
    private RenderGraphResourceId _depthCopy;
    private RenderGraphResourceId _hairShadowMask;
    private RenderGraphResourceId _shadowMap;
    private RenderGraphResourceId _iblAtlas;
    private RenderGraphResourceId _giProbesA;
    private RenderGraphResourceId _giProbesB;
    private bool _hasShadow;
    private bool _hasIbl;
    private bool _hasGi;

    public string Name => "MainGeometryPass";
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public int Order => 0;

    public void Setup(RenderGraphBuilder builder)
    {
        uint width = options.RenderWidth;
        uint height = options.RenderHeight;
        _hdrColor = builder.DeclareTransientTexture("HdrColor", new RhiTextureDesc(
            width, height, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopySrc, DebugName: "HdrColor"));
        _motionVectors = builder.DeclareTransientTexture("MotionVectors", new RhiTextureDesc(
            width, height, RhiFormat.R16G16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "MotionVectors"));
        _indirectColor = builder.DeclareTransientTexture("IndirectColor", new RhiTextureDesc(
            width, height, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "IndirectColor"));
        _normalDepth = builder.DeclareTransientTexture("NormalDepth", new RhiTextureDesc(
            width, height, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "NormalDepth"));
        _sceneDepth = options.EnableDepthPrePass ? builder.FindTexture("SceneDepth")
            : builder.DeclareTransientTexture("SceneDepth", new RhiTextureDesc(
                width, height, RhiFormat.D24_UNorm_S8_UInt, RhiTextureUsage.DepthStencil, DebugName: "SceneDepth"));
        _depthCopy = builder.FindTexture("SceneDepthCopy");
        if (_depthCopy.IsValid) builder.UseTexture(_depthCopy, RhiResourceState.ShaderResource);
        _hairShadowMask = builder.FindTexture("HairShadowMask");
        if (_hairShadowMask.IsValid) builder.UseTexture(_hairShadowMask, RhiResourceState.ShaderResource);

        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
        builder.UseTexture(_motionVectors, RhiResourceState.RenderTarget);
        builder.UseTexture(_indirectColor, RhiResourceState.RenderTarget);
        builder.UseTexture(_normalDepth, RhiResourceState.RenderTarget);
        builder.UseTexture(_sceneDepth, RhiResourceState.DepthWrite);

        _hasShadow = true;
        _shadowMap = builder.FindTexture("ShadowMap");
        builder.UseTexture(_shadowMap, RhiResourceState.ShaderResource);

        _hasIbl = options.EnableSky;
        if (_hasIbl)
        {
            _iblAtlas = builder.FindTexture("IblAtlas");
            builder.UseTexture(_iblAtlas, RhiResourceState.ShaderResource);
        }

        _hasGi = options.EnableProbeGi;
        if (_hasGi)
        {
            _giProbesA = builder.FindTexture("GiProbesA");
            _giProbesB = builder.FindTexture("GiProbesB");
            builder.UseTexture(_giProbesA, RhiResourceState.ShaderResource);
            builder.UseTexture(_giProbesB, RhiResourceState.ShaderResource);
        }
    }

    public void Execute(RenderGraphContext ctx)
    {
        var hdr = ctx.GetTexture(_hdrColor);
        var mv = ctx.GetTexture(_motionVectors);
        var indirect = ctx.GetTexture(_indirectColor);
        var normalDepth = ctx.GetTexture(_normalDepth);
        var depth = ctx.GetTexture(_sceneDepth);
        var shadow = _hasShadow ? ctx.GetTexture(_shadowMap) : RhiTextureHandle.Invalid;
        var ibl = _hasIbl ? ctx.GetTexture(_iblAtlas) : RhiTextureHandle.Invalid;
        var gi = _hasGi
            ? (ctx.Renderer.GiParity == 0 ? ctx.GetTexture(_giProbesA) : ctx.GetTexture(_giProbesB))
            : RhiTextureHandle.Invalid;

        uint w = ctx.Renderer.Options.RenderWidth;
        uint h = ctx.Renderer.Options.RenderHeight;

        ctx.Renderer.BindMainLightingResources(ctx.CommandList, shadow, ibl, gi,
            ctx.GetTexture(_depthCopy), ctx.GetTexture(_hairShadowMask));
        ctx.Renderer.SetMainRenderTargets(ctx.CommandList, hdr, mv, indirect, normalDepth, depth);
        ctx.CommandList.ClearRenderTarget(hdr, options.EnableSky ? Color4.Transparent : Color4.CornflowerBlue);
        ctx.CommandList.ClearRenderTarget(mv, Color4.Transparent);
        ctx.CommandList.ClearRenderTarget(indirect, Color4.Transparent);
        ctx.CommandList.ClearRenderTarget(normalDepth, Color4.Transparent);
        if (!ctx.Scene.PreserveMainDepthStencil && !options.EnableDepthPrePass)
        {
            ctx.CommandList.ClearDepthStencil(depth, 1.0f, 0);
        }

        if (ctx.Scene.ViewCount <= 0)
        {
            var defaultView = RenderView.FromCamera(in ctx.Scene.Camera);
            ctx.CommandList.SetViewport(new RhiViewport(0, 0, w, h));
            ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.ExecuteViewDraws(ctx, in defaultView, viewBit: 1u, shadowOnly: false);
            if (options.EnableSky)
            {
                ctx.Renderer.ExecuteSkyDraw(ctx, hdr, depth, in defaultView, w, h);
            }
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
            if (v > 0)
            {
                ctx.Renderer.SetMainRenderTargets(ctx.CommandList, hdr, mv, indirect, normalDepth, depth);
                ctx.Renderer.BindMainLightingTextures(ctx.CommandList, shadow, ibl, gi,
                    ctx.GetTexture(_depthCopy), ctx.GetTexture(_hairShadowMask));
            }
            ctx.Renderer.ExecuteViewDraws(ctx, in view, viewBit: 1u << v, shadowOnly: false);
            if (options.EnableSky)
            {
                ctx.Renderer.ExecuteSkyDraw(ctx, hdr, depth, in view, (uint)vp.Width, (uint)vp.Height);
            }
        }
    }
}
