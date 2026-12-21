namespace Aibou.Platform.Linux;

internal readonly record struct LinuxAccessibilitySnapshot(
    float TextScaleFactor,
    bool PrefersReducedMotion,
    bool HighContrast,
    ColorBlindFilterMode ColorBlindFilterMode);
