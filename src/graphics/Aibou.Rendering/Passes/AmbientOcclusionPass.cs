using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Evaluates half-resolution horizon-based Ground Truth Ambient Occlusion from the world-normal and linear-depth buffer.
/// </summary>
internal sealed class AmbientOcclusionPass(RendererOptions options) : IRenderPass
{
    private RenderGraphResourceId _normalDepth;
    private RenderGraphResourceId _aoRaw;

    public string Name => "AmbientOcclusionPass";
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public int Order => 0;

    public void Setup(RenderGraphBuilder builder)
    {
        uint halfW = System.Math.Max(1u, options.RenderWidth / 2u);
        uint halfH = System.Math.Max(1u, options.RenderHeight / 2u);
        _normalDepth = builder.FindTexture("NormalDepth");
        _aoRaw = builder.DeclareTransientTexture("AoRaw", new RhiTextureDesc(
            halfW, halfH, RhiFormat.R16G16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "AoRaw"));

        builder.UseTexture(_normalDepth, RhiResourceState.ShaderResource);
        builder.UseTexture(_aoRaw, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        ctx.Renderer.ExecuteGtao(ctx, ctx.GetTexture(_normalDepth), ctx.GetTexture(_aoRaw));
    }
}
