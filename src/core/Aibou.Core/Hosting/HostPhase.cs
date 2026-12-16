namespace Aibou.Core.Hosting;

/// <summary>Options used when declaring a named host execution phase.</summary>
public sealed class HostPhaseOptions
{
    /// <summary>Gets the phases that must run before this phase.</summary>
    public IList<string> After { get; } = new List<string>();

    /// <summary>Gets the phases that must run after this phase.</summary>
    public IList<string> Before { get; } = new List<string>();

    /// <summary>Gets aliases accepted for this phase.</summary>
    public IList<string> Aliases { get; } = new List<string>();
}
