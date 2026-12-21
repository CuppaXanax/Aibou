namespace Aibou.Platform.Web;

internal sealed class WebAccessibilitySettings : IAccessibilitySettings
{
    private float _dpiScale = 1.0f;
    private float _textScaleFactor = 1.0f;
    private bool _prefersReducedMotion;
    private bool _highContrast;
    private ColorBlindFilterMode _colorBlindFilterMode;

    public float DpiScale => _dpiScale;
    public float TextScaleFactor => _textScaleFactor;
    public bool PrefersReducedMotion => _prefersReducedMotion;
    public bool HighContrast => _highContrast;
    public ColorBlindFilterMode ColorBlindFilterMode => _colorBlindFilterMode;

    internal void Update(
        float dpiScale,
        float textScaleFactor,
        bool prefersReducedMotion,
        bool highContrast,
        int colorBlindFilterMode)
    {
        _dpiScale = IsPositiveFinite(dpiScale) ? dpiScale : 1.0f;
        _textScaleFactor = IsPositiveFinite(textScaleFactor) ? textScaleFactor : 1.0f;
        _prefersReducedMotion = prefersReducedMotion;
        _highContrast = highContrast;
        _colorBlindFilterMode = colorBlindFilterMode is >= 0 and <= 3
            ? (ColorBlindFilterMode)colorBlindFilterMode
            : ColorBlindFilterMode.None;
    }

    private static bool IsPositiveFinite(float value) => float.IsFinite(value) && value > 0;
}
