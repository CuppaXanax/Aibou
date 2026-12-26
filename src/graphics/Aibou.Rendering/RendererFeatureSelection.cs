namespace Aibou.Rendering;

/// <summary>One feature decision made while adapting renderer options to a device.</summary>
public sealed class RendererFeatureSelection
{
    internal RendererFeatureSelection(string feature, bool enabled, string reason)
    {
        Feature = feature;
        Enabled = enabled;
        Reason = reason;
    }

    /// <summary>Gets the selected feature name.</summary>
    public string Feature { get; }
    /// <summary>Gets whether the feature is enabled.</summary>
    public bool Enabled { get; }
    /// <summary>Gets the reason for the selected state.</summary>
    public string Reason { get; }
}
