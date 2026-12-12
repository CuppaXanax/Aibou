using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>Filters the display-encoded LDR target after HDR effects are applied once.</summary>
internal sealed class FxaaPass(RendererOptions options, RhiFormat outputFormat) : IRenderPass
{
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _target;

    /// <inheritdoc />
    public string Name => "FxaaPass";
    /// <inheritdoc />
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    /// <inheritdoc />
    public int Order => 1;

    /// <inheritdoc />
    public void Setup(RenderGraphBuilder builder)
    {
        _source = builder.FindTexture("LdrTarget");
        _target = options.UseInternalResolution
            ? builder.DeclareTransientTexture("PostTarget", new RhiTextureDesc(options.RenderWidth,
                options.RenderHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : builder.FindTexture("BackBuffer");
        builder.UseTexture(_source, RhiResourceState.ShaderResource);
        builder.UseTexture(_target, RhiResourceState.RenderTarget);
    }

    /// <inheritdoc />
    public void Execute(RenderGraphContext ctx) =>
        ctx.Renderer.ExecuteFxaa(ctx, ctx.GetTexture(_source), ctx.GetTexture(_target));
}
