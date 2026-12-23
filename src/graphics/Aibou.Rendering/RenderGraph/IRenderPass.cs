namespace Aibou.Rendering.RenderGraph;

/// <summary>Defines the contract for render pass operations.</summary>
public interface IRenderPass
{
    /// <summary>Gets the pass name used in render-graph diagnostics and GPU timing scopes.</summary>
    string Name { get; }
    /// <summary>Gets the broad execution band for this pass.</summary>
    RenderPassStage Stage { get; }
    /// <summary>Gets the order within the stage. Lower values run first; ties follow registration order.</summary>
    int Order => 0;
    /// <summary>Gets the execution scope used for frames with screen views.</summary>
    RenderPassScope Scope => RenderPassScope.PerView;
    /// <summary>Creates per-frame resources and configures the pass before execution.</summary>
    void Setup(RenderGraphBuilder builder);
    /// <summary>Records commands for this pass using the resources declared in <see cref="Setup"/>.</summary>
    void Execute(RenderGraphContext context);
}
