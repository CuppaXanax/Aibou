namespace Aibou.Platform;

/// <summary>Exposes accessibility and scaling preferences reported by the host platform.</summary>
public interface IAccessibilitySettings
{
    /// <summary>Gets the display scaling factor associated with the platform window.</summary>
    float DpiScale { get; }
    /// <summary>Gets the preferred text scaling multiplier.</summary>
    float TextScaleFactor { get; }
    /// <summary>Gets whether the platform prefers reduced motion.</summary>
    bool PrefersReducedMotion { get; }
    /// <summary>Gets whether the platform has high-contrast mode enabled.</summary>
    bool HighContrast { get; }
    /// <summary>Gets the active color-blind filter mode reported by the platform.</summary>
    ColorBlindFilterMode ColorBlindFilterMode { get; }
}
