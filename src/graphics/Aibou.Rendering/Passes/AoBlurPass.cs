using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Applies a half-resolution depth-aware 5x5 bilateral filter to the raw ambient occlusion buffer.
/// </summary>
internal sealed class AoBlurPass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _aoRaw;
    private RenderGraphResourceId _aoFinal;

    public string Name => "AoBlurPass";
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 10;

    public void Setup(RenderGraphBuilder builder)
    {
        uint halfW = System.Math.Max(1u, options.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, options.RenderHeight / 2u);
        _aoRaw = builder.FindTexture("AoRaw");
        _aoFinal = builder.DeclareTransientTexture("AoFinal", new RhiTextureDesc(
            halfW, halfH, RhiFormat.R16G16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "AoFinal"));

        builder.UseTexture(_aoRaw, RhiResourceState.ShaderResource);
        builder.UseTexture(_aoFinal, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        ctx.Renderer.ExecuteAoBlur(ctx, ctx.GetTexture(_aoRaw), ctx.GetTexture(_aoFinal));
    }
}
