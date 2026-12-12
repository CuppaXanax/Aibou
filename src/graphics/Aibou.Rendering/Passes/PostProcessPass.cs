using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Resolves the HDR scene color buffer into the output backbuffer with tone mapping, vignette, and display encoding during <see cref="RenderPassStage.PostProcess"/>.
/// </summary>
internal sealed class PostProcessPass(RendererOptions options, RhiFormat outputFormat) : IRenderPass
{
    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _backBuffer;
    private RenderGraphResourceId _bloomColor;

    public string Name => "PostProcessPass";
    public RenderPassStage Stage => RenderPassStage.PostProcess;

    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = builder.FindTexture("RetroGlow");
        if (!_hdrColor.IsValid) _hdrColor = builder.FindTexture("HdrColor");
        _backBuffer = options.EnableFxaa
            ? builder.DeclareTransientTexture("LdrTarget", new RhiTextureDesc(options.RenderWidth,
                options.RenderHeight, RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "LdrTarget"))
            : options.UseInternalResolution
            ? builder.DeclareTransientTexture("PostTarget", new RhiTextureDesc(options.RenderWidth,
                options.RenderHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : builder.FindTexture("BackBuffer");
        _bloomColor = builder.FindTexture("BloomTexture");
        if (_bloomColor.IsValid) builder.UseTexture(_bloomColor, RhiResourceState.ShaderResource);
        builder.UseTexture(_hdrColor, RhiResourceState.ShaderResource);
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        ctx.Renderer.ExecutePostProcess(ctx, ctx.GetTexture(_hdrColor), ctx.GetTexture(_backBuffer),
            ctx.GetTexture(_bloomColor));
    }
}
