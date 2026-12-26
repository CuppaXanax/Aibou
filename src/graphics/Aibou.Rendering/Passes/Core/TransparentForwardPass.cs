using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders alpha-blended and additive transparent geometry back-to-front into the HDR color target with read-only depth testing after indirect compositing.
/// </summary>
internal sealed class TransparentForwardPass(RendererOptions options) : IRenderPass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _sceneDepth;
    private RenderGraphResourceId _depthCopy;
    private RenderGraphResourceId _sceneDepthNoHair;
    private RenderGraphResourceId _shadowMap;
    private RenderGraphResourceId _localShadowAtlas;
    private RenderGraphResourceId _iblAtlas;
    private RenderGraphResourceId _giProbesA;
    private RenderGraphResourceId _giProbesB;
    private bool _hasShadow;
    private bool _hasLocalShadow;
    private bool _hasIbl;
    private bool _hasGi;

    /// <inheritdoc />
    public string Name => "TransparentForwardPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Lighting;

    /// <inheritdoc />
    public int Order => 30;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture(options.MsaaSampleCount > 1 ? "HdrColorMsaa" : "HdrColor");
        _sceneDepth = builder.FindTexture("SceneDepth");
        _depthCopy = builder.FindTexture("SceneDepthCopy");
        if (_depthCopy.IsValid)
        {
            builder.UseTexture(_depthCopy, RhiResourceState.ShaderResource);
        }
        _sceneDepthNoHair = builder.FindTexture("SceneDepthNoHair");
        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
        builder.UseTexture(_sceneDepth, RhiResourceState.DepthWrite);
        if (_sceneDepthNoHair.IsValid)
        {
            builder.UseTexture(_sceneDepthNoHair, RhiResourceState.ShaderResource);
        }

        _hasShadow = true;
        _shadowMap = builder.FindTexture("ShadowMap");
        builder.UseTexture(_shadowMap, RhiResourceState.ShaderResource);

        _localShadowAtlas = builder.FindTexture("LocalShadowAtlas");
        _hasLocalShadow = _localShadowAtlas.IsValid;
        if (_hasLocalShadow)
        {
            builder.UseTexture(_localShadowAtlas, RhiResourceState.ShaderResource);
        }

        _hasIbl = options.EnableSky;
        if (_hasIbl)
        {
            _iblAtlas = builder.FindTexture("IblAtlas");
            builder.UseTexture(_iblAtlas, RhiResourceState.ShaderResource);
        }

        _hasGi = options.EnableProbeGi;
        if (_hasGi)
        {
            _giProbesA = builder.FindTexture(ProbeAtlasNames.A);
            _giProbesB = builder.FindTexture(ProbeAtlasNames.B);
            builder.UseTexture(_giProbesA, RhiResourceState.ShaderResource);
            builder.UseTexture(_giProbesB, RhiResourceState.ShaderResource);
        }
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if (!ctx.Renderer.Draws.HasTransparentDrawsInScene(ctx.Scene))
        {
            return;
        }

        var hdr = ctx.GetTexture(_hdrColor);
        var depth = ctx.GetTexture(_sceneDepth);
        var shadow = _hasShadow ? ctx.GetTexture(_shadowMap) : RhiTextureHandle.Invalid;
        var localShadow = _hasLocalShadow ? ctx.GetTexture(_localShadowAtlas) : RhiTextureHandle.Invalid;
        var ibl = _hasIbl ? ctx.GetTexture(_iblAtlas) : RhiTextureHandle.Invalid;
        RhiTextureHandle bakedLightmap = ctx.Renderer.Draws.EnsureBakedLightmapTexture(ctx.Scene.BakedLightmap);
        var gi = _hasGi
            ? (ctx.Renderer.GiParity == 0 ? ctx.GetTexture(_giProbesA) : ctx.GetTexture(_giProbesB))
            : RhiTextureHandle.Invalid;

        uint w = ctx.RenderWidth;
        uint h = ctx.RenderHeight;

        ctx.Renderer.Draws.BindMainLightingResources(ctx.CommandList, shadow, ibl, gi,
            sceneDepthCopy: _depthCopy.IsValid ? ctx.GetTexture(_depthCopy) : RhiTextureHandle.Invalid,
            sceneDepthNoHair: ctx.GetTexture(_sceneDepthNoHair), localShadowAtlas: localShadow, bakedLightmap: bakedLightmap);
        ctx.Renderer.Draws.SetTransparentRenderTargets(ctx.CommandList, hdr, depth);

        if (ctx.Scene.ViewCount <= 0)
        {
            var defaultView = RenderView.FromCamera(in ctx.Scene.Camera);
            ctx.CommandList.SetViewport(new RhiViewport(0, 0, w, h));
            ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.Draws.ExecuteTransparentDraws(ctx, in defaultView, viewBit: 1u);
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
            ctx.Renderer.Draws.ExecuteTransparentDraws(ctx, in view, viewBit: 1u << v);
        }
    }
}
