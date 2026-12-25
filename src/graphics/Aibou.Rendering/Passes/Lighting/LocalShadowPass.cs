using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders shadow-casting geometry into the budgeted local-light shadow atlas during <see cref="RenderPassStage.Shadow"/>.
/// </summary>
internal sealed class LocalShadowPass(RendererOptions options, RenderScene scene) : IRenderPass
{
    private RenderGraphResourceId _localShadowAtlas = RenderGraphResourceId.Invalid;
    private RenderGraphResourceId _previousLocalShadowAtlas = RenderGraphResourceId.Invalid;
    private bool _cacheAtlas;

    /// <inheritdoc />
    public string Name => "LocalShadowPass";

    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.Shadow;

    /// <inheritdoc />
    public RenderPassScope Scope => RenderPassScope.BeforeViews;

    /// <inheritdoc />
    public int Order => 5;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        if (options.MaxShadowedSpotLights <= 0 && options.MaxShadowedPointLights <= 0 && options.MaxShadowedAreaLights <= 0)
        {
            _localShadowAtlas = RenderGraphResourceId.Invalid;
            _previousLocalShadowAtlas = RenderGraphResourceId.Invalid;
            return;
        }

        uint atlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(options.LocalShadowAtlasSize);
        var desc = new RhiTextureDesc(
            atlasSize,
            atlasSize,
            RhiFormat.D32_Float,
            RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource |
                (scene.CacheLocalShadows ? RhiTextureUsage.CopySrc | RhiTextureUsage.CopyDst : (RhiTextureUsage)0),
            DebugName: "LocalShadowAtlas");
        _cacheAtlas = scene.CacheLocalShadows;
        if (_cacheAtlas)
        {
            (_localShadowAtlas, _previousLocalShadowAtlas) = builder.DeclareHistoryTexture("LocalShadowAtlas", desc);
            builder.CopyTexture(_previousLocalShadowAtlas, _localShadowAtlas);
            builder.UseTexture(_previousLocalShadowAtlas, RhiResourceState.CopySource);
        }
        else
        {
            _localShadowAtlas = builder.DeclareTransientTexture("LocalShadowAtlas", desc);
            _previousLocalShadowAtlas = RenderGraphResourceId.Invalid;
        }
        builder.UseTexture(_localShadowAtlas, RhiResourceState.DepthWrite);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if ((options.MaxShadowedSpotLights <= 0 && options.MaxShadowedPointLights <= 0 && options.MaxShadowedAreaLights <= 0) || !_localShadowAtlas.IsValid)
        {
            return;
        }

        var depth = ctx.GetTexture(_localShadowAtlas);
        var previousDepth = _cacheAtlas ? ctx.GetTexture(_previousLocalShadowAtlas) : RhiTextureHandle.Invalid;
        uint atlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(options.LocalShadowAtlasSize);
        ctx.Renderer.Draws.ExecuteLocalShadowDraws(ctx, depth, previousDepth, atlasSize, _cacheAtlas);
    }
}
