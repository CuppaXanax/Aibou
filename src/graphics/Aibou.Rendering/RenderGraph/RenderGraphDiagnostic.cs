namespace Aibou.Rendering.RenderGraph;

/// <summary>A capture diagnostic paired with a suggested next action.</summary>
public readonly struct RenderGraphDiagnostic
{
    internal RenderGraphDiagnostic(
        string code,
        RenderGraphDiagnosticSeverity severity,
        string message,
        string recommendation,
        string? passName = null)
    {
        Code = code;
        Severity = severity;
        Message = message;
        Recommendation = recommendation;
        PassName = passName;
    }

    /// <summary>Gets the stable diagnostic code.</summary>
    public string Code { get; }
    /// <summary>Gets the diagnostic severity.</summary>
    public RenderGraphDiagnosticSeverity Severity { get; }
    /// <summary>Gets the observed condition.</summary>
    public string Message { get; }
    /// <summary>Gets the suggested investigation or remediation.</summary>
    public string Recommendation { get; }
    /// <summary>Gets the related pass name, when applicable.</summary>
    public string? PassName { get; }
}
