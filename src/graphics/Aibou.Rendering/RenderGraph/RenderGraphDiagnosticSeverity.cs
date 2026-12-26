namespace Aibou.Rendering.RenderGraph;

/// <summary>Severity level for a render-graph capture diagnostic.</summary>
public enum RenderGraphDiagnosticSeverity
{
    /// <summary>Useful information that does not indicate a likely issue.</summary>
    Info,
    /// <summary>A likely performance or graph-structure issue to investigate.</summary>
    Warning
}
