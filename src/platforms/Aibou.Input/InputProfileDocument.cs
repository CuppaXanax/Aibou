namespace Aibou.Input;

/// <summary>
/// Represents a versioned, human-diffable JSON profile containing custom input bindings keyed by action name.
/// </summary>
public sealed class InputProfileDocument
{
    /// <summary>Gets or sets the profile schema version.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Gets or sets the map from registered action names to their serialized binding lists.</summary>
    public Dictionary<string, List<InputBindingRecord>> Actions { get; set; } = new(StringComparer.Ordinal);
}
