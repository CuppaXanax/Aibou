using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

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
        builder.UseTexture(_source, RHIResourceState.ResolveSource);
        _destination = builder.DeclareTransientTexture("HdrColor", new RHITextureDesc(
            builder.RenderWidth,
            builder.RenderHeight,
            RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource | RHITextureUsage.CopySrc | RHITextureUsage.CopyDst,
            DebugName: "HdrColor"));
        builder.UseTexture(_destination, RHIResourceState.ResolveDest);
    }

    public void Execute(RenderGraphContext ctx) =>
        ctx.CommandList.ResolveTexture(ctx.GetTexture(_destination), ctx.GetTexture(_source));
}
