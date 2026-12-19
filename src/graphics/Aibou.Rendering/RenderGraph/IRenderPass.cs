using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>Defines the contract for render pass operations.</summary>
public interface IRenderPass
{
    /// <summary>Gets the pass name used in render-graph diagnostics and GPU timing scopes.</summary>
    string Name { get; }
    /// <summary>Gets the stage.</summary>
    RenderPassStage Stage { get; }
    /// <summary>Gets the order.</summary>
    int Order => 0;
    /// <summary>Gets the execution scope used for frames with screen views.</summary>
    RenderPassScope Scope => RenderPassScope.PerView;
    /// <summary>Creates per-frame resources and configures the pass before execution.</summary>
    void Setup(RenderGraphBuilder builder);
    /// <summary>Runs this system for its scheduled world phase.</summary>
    void Execute(RenderGraphContext context);
}
