namespace Aibou.Rendering;

/// <summary>Optional quality profile applied to renderer options before resource creation.</summary>
public enum RendererQualityPreset : byte
{
    /// <summary>Preserve the explicitly configured options and existing defaults.</summary>
    None,
    /// <summary>Use a memory-conscious profile intended for mobile and integrated devices.</summary>
    Mobile,
    /// <summary>Use an enhanced desktop profile, automatically constrained by actual device capabilities.</summary>
    Desktop,
    /// <summary>Select a mobile or desktop profile from the effective device classification.</summary>
    Automatic
}
