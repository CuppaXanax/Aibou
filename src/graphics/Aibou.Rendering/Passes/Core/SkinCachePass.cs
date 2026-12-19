using Aibou.Rendering.RenderGraph;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Render graph pass executing <see cref="Skinning.GpuSkinCache"/> once per frame before shadow, depth,
/// main geometry, outline, and RSM passes so animated meshes are skinned and morphed once in compute.
/// </summary>
internal sealed class SkinCachePass : IRenderPass
{
    public string Name => "SkinCachePass";
    public RenderPassStage Stage => RenderPassStage.Shadow;
    public RenderPassScope Scope => RenderPassScope.BeforeViews;

    public void Setup(RenderGraphBuilder builder)
    {
        // Compute skinning writes into the ring-buffered GPU skin cache buffer managed by RendererSubsystem.
    }

    public void Execute(RenderGraphContext context)
    {
        context.Renderer.ExecuteSkinCache(context.CommandList);
    }
}
