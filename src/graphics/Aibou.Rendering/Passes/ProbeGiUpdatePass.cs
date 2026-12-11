using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Updates the ping-pong SH-L1 irradiance probe atlas by injecting virtual point lights sampled from the reflective shadow map.
/// </summary>
internal sealed class ProbeGiUpdatePass(RendererSubsystem renderer) : IRenderPass
{
    private RenderGraphResourceId _rsmAlbedo;
    private RenderGraphResourceId _rsmNormal;
    private RenderGraphResourceId _rsmPosition;
    private RenderGraphResourceId _probesA;
    private RenderGraphResourceId _probesB;

    public string Name => "ProbeGiUpdatePass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public int Order => 20;

    public void Setup(RenderGraphBuilder builder)
    {
        _rsmAlbedo = builder.FindTexture("RsmAlbedo");
        _rsmNormal = builder.FindTexture("RsmNormal");
        _rsmPosition = builder.FindTexture("RsmPosition");

        uint atlasW = System.Math.Max(6u, renderer.GiAtlasWidth);
        uint atlasH = System.Math.Max(4u, renderer.GiAtlasHeight);
        var descA = new RhiTextureDesc(atlasW, atlasH, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "GiProbesA");
        var descB = new RhiTextureDesc(atlasW, atlasH, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "GiProbesB");

        _probesA = builder.DeclareTransientTexture("GiProbesA", descA);
        _probesB = builder.DeclareTransientTexture("GiProbesB", descB);

        builder.UseTexture(_rsmAlbedo, RhiResourceState.ShaderResource);
        builder.UseTexture(_rsmNormal, RhiResourceState.ShaderResource);
        builder.UseTexture(_rsmPosition, RhiResourceState.ShaderResource);

        if (renderer.GiParity == 0)
        {
            builder.UseTexture(_probesB, RhiResourceState.ShaderResource);
            builder.UseTexture(_probesA, RhiResourceState.RenderTarget);
        }
        else
        {
            builder.UseTexture(_probesA, RhiResourceState.ShaderResource);
            builder.UseTexture(_probesB, RhiResourceState.RenderTarget);
        }
    }

    public void Execute(RenderGraphContext ctx)
    {
        var rsmAlbedo = ctx.GetTexture(_rsmAlbedo);
        var rsmNormal = ctx.GetTexture(_rsmNormal);
        var rsmPosition = ctx.GetTexture(_rsmPosition);
        var prev = renderer.GiParity == 0 ? ctx.GetTexture(_probesB) : ctx.GetTexture(_probesA);
        var curr = renderer.GiParity == 0 ? ctx.GetTexture(_probesA) : ctx.GetTexture(_probesB);

        ctx.Renderer.ExecuteProbeGiUpdate(ctx, rsmAlbedo, rsmNormal, rsmPosition, prev, curr);
    }
}
