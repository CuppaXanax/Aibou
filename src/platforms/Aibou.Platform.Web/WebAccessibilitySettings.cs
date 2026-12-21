namespace Aibou.Platform.Web;

internal sealed class WebAccessibilitySettings : IAccessibilitySettings
{
    private bool _prefersReducedMotion;
    private bool _prefersHighContrast;
    private bool _usesForcedColors;
    private bool _prefersInvertedColors;
    private bool _prefersReducedTransparency;

    public bool PrefersReducedMotion => _prefersReducedMotion;
    public bool PrefersHighContrast => _prefersHighContrast;
    public bool UsesForcedColors => _usesForcedColors;
    public bool PrefersInvertedColors => _prefersInvertedColors;
    public bool PrefersReducedTransparency => _prefersReducedTransparency;

    public event Action<bool>? ReducedMotionChanged;
    public event Action<bool>? HighContrastChanged;
    public event Action<bool>? ForcedColorsChanged;
    public event Action<bool>? InvertedColorsChanged;
    public event Action<bool>? ReducedTransparencyChanged;

    internal void Update(
        bool prefersReducedMotion,
        bool prefersHighContrast,
        bool usesForcedColors,
        bool prefersInvertedColors,
        bool prefersReducedTransparency)
    {
        Set(ref _prefersReducedMotion, prefersReducedMotion, ReducedMotionChanged);
        Set(ref _prefersHighContrast, prefersHighContrast, HighContrastChanged);
        Set(ref _usesForcedColors, usesForcedColors, ForcedColorsChanged);
        Set(ref _prefersInvertedColors, prefersInvertedColors, InvertedColorsChanged);
        Set(ref _prefersReducedTransparency, prefersReducedTransparency, ReducedTransparencyChanged);
    }

    private static void Set(ref bool current, bool value, Action<bool>? changed)
    {
        if (current == value)
        {
            return;
        }

        current = value;
        changed?.Invoke(value);
    }
}
