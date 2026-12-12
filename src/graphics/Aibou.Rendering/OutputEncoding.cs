namespace Aibou.Rendering;

/// <summary>
/// Specifies the display transfer encoding applied at the end of the post-process pass.
/// </summary>
public enum OutputEncoding : uint
{
    /// <summary>
    /// Applies piecewise linear-to-sRGB encoding. This is the default.
    /// </summary>
    Srgb = 0,

    /// <summary>
    /// Outputs linear values clamped to [0, 1] without sRGB transfer encoding.
    /// </summary>
    Linear = 1,

    /// <summary>
    /// Outputs exact color values without sRGB transfer encoding or vignette darkening.
    /// Combined with <see cref="TonemapMode.None"/>, preserves exact linear/hex color values end to end.
    /// </summary>
    Passthrough = 2
}
