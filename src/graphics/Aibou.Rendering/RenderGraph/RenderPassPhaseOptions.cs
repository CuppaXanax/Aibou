namespace Aibou.Rendering.RenderGraph;

/// <summary>Options used when declaring a named render-pass phase.</summary>
public sealed class RenderPassPhaseOptions
{
    /// <summary>Gets the phases that must run before this phase.</summary>
    public IList<string> After { get; } = new List<string>();

    /// <summary>Gets the phases that must run after this phase.</summary>
    public IList<string> Before { get; } = new List<string>();

    /// <summary>Gets aliases accepted for this phase.</summary>
    public IList<string> Aliases { get; } = new List<string>();
}
