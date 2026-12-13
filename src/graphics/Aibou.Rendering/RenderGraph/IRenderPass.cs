using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Defines the contract for render pass operations.</summary>
public interface IRenderPass
{
    /// <summary>Gets the name.</summary>
    string Name { get; }
    /// <summary>Gets the stage.</summary>
    RenderPassStage Stage { get; }
    /// <summary>Gets the order.</summary>
    int Order => 0;
    /// <summary>Performs the setup operation.</summary>
    void Setup(RenderGraphBuilder builder);
    /// <summary>Performs the execute operation.</summary>
    void Execute(RenderGraphContext context);
}
