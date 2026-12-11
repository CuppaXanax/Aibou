using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Renders light-aligned albedo, world normal, world position, and depth buffers for reflective shadow map global illumination.
/// </summary>
internal sealed class ReflectiveShadowMapPass(uint size) : IRenderPass
{
    private RenderGraphResourceId _rsmAlbedo;
    private RenderGraphResourceId _rsmNormal;
    private RenderGraphResourceId _rsmPosition;
    private RenderGraphResourceId _rsmDepth;

    public string Name => "ReflectiveShadowMapPass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 10;

    public void Setup(RenderGraphBuilder builder)
    {
        uint res = System.Math.Max(32u, size);
        _rsmAlbedo = builder.DeclareTransientTexture("RsmAlbedo", new RhiTextureDesc(
            res, res, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RsmAlbedo"));
        _rsmNormal = builder.DeclareTransientTexture("RsmNormal", new RhiTextureDesc(
            res, res, RhiFormat.R8G8B8A8_UNorm, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RsmNormal"));
        _rsmPosition = builder.DeclareTransientTexture("RsmPosition", new RhiTextureDesc(
            res, res, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "RsmPosition"));
        _rsmDepth = builder.DeclareTransientTexture("RsmDepth", new RhiTextureDesc(
            res, res, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil | RhiTextureUsage.ShaderResource, DebugName: "RsmDepth"));

        builder.UseTexture(_rsmAlbedo, RhiResourceState.RenderTarget);
        builder.UseTexture(_rsmNormal, RhiResourceState.RenderTarget);
        builder.UseTexture(_rsmPosition, RhiResourceState.RenderTarget);
        builder.UseTexture(_rsmDepth, RhiResourceState.DepthWrite);
    }

    public void Execute(RenderGraphContext ctx)
    {
        ctx.Renderer.ExecuteRsmDraws(
            ctx,
            ctx.GetTexture(_rsmAlbedo),
            ctx.GetTexture(_rsmNormal),
            ctx.GetTexture(_rsmPosition),
            ctx.GetTexture(_rsmDepth),
            System.Math.Max(32u, size));
    }
}
