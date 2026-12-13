namespace Aibou.Core.Accessibility;

/// <summary>
/// Stores mutable runtime accessibility preferences such as color-vision filtering, reduced motion, subtitle scaling, and high-contrast mode.
/// </summary>
public sealed class AccessibilitySettings
{
    private float _colorBlindStrength = 1.0f;

    /// <summary>
    /// Gets or sets the active color-vision deficiency correction or simulation mode. The default is <see cref="ColorBlindMode.None"/>.
    /// </summary>
    public ColorBlindMode ColorBlindMode { get; set; }

    /// <summary>
    /// Gets or sets the blending strength of the active <see cref="ColorBlindMode"/> filter, clamped to the inclusive range [0, 1]. The default is 1.0.
    /// </summary>
    public float ColorBlindStrength
    {
        get => _colorBlindStrength;
        set => _colorBlindStrength = System.Math.Clamp(value, 0.0f, 1.0f);
    }

    /// <summary>
    /// Gets or sets a value indicating whether camera shake, screen transitions, and other non-essential motion should be suppressed. The default is <see langword="false"/>.
    /// </summary>
    public bool ReducedMotion { get; set; }

    /// <summary>
    /// Gets or sets the user-configured multiplier for non-essential motion effects when <see cref="ReducedMotion"/> is <see langword="false"/>. The default is 1.0.
    /// </summary>
    public float MotionScale { get; set; } = 1.0f;

    /// <summary>
    /// Gets the effective motion scale factor, returning 0.0 when <see cref="ReducedMotion"/> is <see langword="true"/> and <see cref="MotionScale"/> otherwise.
    /// </summary>
    public float EffectiveMotionScale => ReducedMotion ? 0.0f : MotionScale;

    /// <summary>
    /// Gets or sets the text scale multiplier for subtitles and captions. The default is 1.0.
    /// </summary>
    public float SubtitleScale { get; set; } = 1.0f;

    /// <summary>
    /// Gets or sets a value indicating whether high-contrast presentation cues should be enabled. The default is <see langword="false"/>.
    /// </summary>
    public bool HighContrast { get; set; }
}
