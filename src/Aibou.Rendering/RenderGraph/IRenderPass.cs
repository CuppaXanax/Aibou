using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

public interface IRenderPass
{
    string Name { get; }
    RenderPassStage Stage { get; }
    int Order => 0;
    void Setup(RenderGraphBuilder builder);
    void Execute(RenderGraphContext context);
}
