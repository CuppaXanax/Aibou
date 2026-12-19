using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders shadow-casting geometry into a 4x4 local spot-light shadow atlas during <see cref="RenderPassStage.Shadow"/>.
/// </summary>
internal sealed class LocalShadowPass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _localShadowAtlas = RenderGraphResourceId.Invalid;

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
        if (options.MaxShadowedSpotLights <= 0)
        {
            _localShadowAtlas = RenderGraphResourceId.Invalid;
            return;
        }

        uint atlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(options.LocalShadowAtlasSize);
        _localShadowAtlas = builder.DeclareTransientTexture("LocalShadowAtlas", new RhiTextureDesc(
            atlasSize,
            atlasSize,
            RhiFormat.D32_Float,
            RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource,
            DebugName: "LocalShadowAtlas"));
        builder.UseTexture(_localShadowAtlas, RhiResourceState.DepthWrite);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx)
    {
        if (options.MaxShadowedSpotLights <= 0 || !_localShadowAtlas.IsValid)
        {
            return;
        }

        var depth = ctx.GetTexture(_localShadowAtlas);
        uint atlasSize = ClusterMath.NormalizeLocalShadowAtlasSize(options.LocalShadowAtlasSize);
        ctx.Renderer.Draws.ExecuteLocalShadowDraws(ctx, depth, atlasSize);
    }
}
