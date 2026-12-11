using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Bakes a five-level roughness specular environment atlas in octahedral projection whenever the Preetham sky parameters change.
/// </summary>
internal sealed class SkyIblBakePass : IRenderPass
{
    public const uint TileSize = 64;
    public const uint LevelCount = 5;
    public const uint AtlasWidth = TileSize * LevelCount;
    public const uint AtlasHeight = TileSize;

    private RenderGraphResourceId _iblAtlas;

    public string Name => "SkyIblBakePass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => -10;

    public void Setup(RenderGraphBuilder builder)
    {
        _iblAtlas = builder.DeclareTransientTexture("IblAtlas", new RhiTextureDesc(
            AtlasWidth,
            AtlasHeight,
            RhiFormat.R16G16B16A16_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
            DebugName: "IblAtlas"));
        builder.UseTexture(_iblAtlas, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var atlas = ctx.GetTexture(_iblAtlas);
        ctx.Renderer.ExecuteIblBake(ctx, atlas);
    }
}
