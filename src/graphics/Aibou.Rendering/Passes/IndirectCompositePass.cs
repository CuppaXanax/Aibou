using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Composites ambient-occluded indirect lighting additively onto the HDR color buffer, or renders diagnostic lighting debug views.
/// </summary>
internal sealed class IndirectCompositePass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _indirectColor;
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _aoFinal;
    private bool _hasAo;

    public string Name => "IndirectCompositePass";
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 20;

    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture("HdrColor");
        _indirectColor = builder.FindTexture("IndirectColor");
        _normalDepth = builder.FindTexture("NormalDepth");
        _hasAo = options.EnableSsao;

        builder.UseTexture(_indirectColor, RhiResourceState.ShaderResource);
        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        if (_hasAo)
        {
            _aoFinal = builder.FindTexture("AoFinal");
            builder.UseTexture(_aoFinal, RhiResourceState.ShaderResource);
        }

        builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        var hdr = ctx.GetTexture(_hdrColor);
        var indirect = ctx.GetTexture(_indirectColor);
        var normalDepth = ctx.GetTexture(_normalDepth);
        var aoFinal = _hasAo ? ctx.GetTexture(_aoFinal) : RhiTextureHandle.Invalid;
        ctx.Renderer.ExecuteIndirectComposite(ctx, hdr, indirect, normalDepth, aoFinal);
    }
}
