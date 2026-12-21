namespace Aibou.Platform;

/// <summary>Exposes accessibility preferences reported by the host platform.</summary>
public interface IAccessibilitySettings
{
    /// <summary>Gets whether the platform prefers reduced motion.</summary>
    bool PrefersReducedMotion { get; }
    /// <summary>Gets whether the platform prefers increased contrast.</summary>
    bool PrefersHighContrast { get; }
    /// <summary>Gets whether the platform is forcing a restricted color palette.</summary>
    bool UsesForcedColors { get; }
    /// <summary>Gets whether the platform prefers inverted colors.</summary>
    bool PrefersInvertedColors { get; }
    /// <summary>Gets whether the platform prefers reduced transparency.</summary>
    bool PrefersReducedTransparency { get; }

    /// <summary>Raised when the reduced-motion preference changes.</summary>
    event Action<bool>? ReducedMotionChanged;
    /// <summary>Raised when the high-contrast preference changes.</summary>
    event Action<bool>? HighContrastChanged;
    /// <summary>Raised when forced colors become active or inactive.</summary>
    event Action<bool>? ForcedColorsChanged;
    /// <summary>Raised when the inverted-colors preference changes.</summary>
    event Action<bool>? InvertedColorsChanged;
    /// <summary>Raised when the reduced-transparency preference changes.</summary>
    event Action<bool>? ReducedTransparencyChanged;
}
