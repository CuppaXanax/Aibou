using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

internal sealed class MsaaResolvePass : IRenderPass
{
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _destination;

    public string Name => "MsaaResolvePass";
    public RenderPassScope Scope => RenderPassScope.PerView;
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 40;

    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("HdrColorMsaa");
        builder.UseTexture(_source, RhiResourceState.ResolveSource);
        _destination = builder.DeclareTransientTexture("HdrColor", new RhiTextureDesc(
            builder.RenderWidth,
            builder.RenderHeight,
            RhiFormat.R16G16B16A16_Float,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource | RhiTextureUsage.CopySrc | RhiTextureUsage.CopyDst,
            DebugName: "HdrColor"));
        builder.UseTexture(_destination, RhiResourceState.ResolveDest);
    }

    public void Execute(RenderGraphContext ctx) =>
        ctx.CommandList.ResolveTexture(ctx.GetTexture(_destination), ctx.GetTexture(_source));
}
