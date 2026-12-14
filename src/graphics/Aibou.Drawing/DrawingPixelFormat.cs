namespace Aibou.Drawing;

/// <summary>Pixel layouts supported by drawing images and targets.</summary>
public enum DrawingPixelFormat
{
    /// <summary>Four linear unsigned normalized channels in red, green, blue, alpha order.</summary>
    Rgba8Unorm,
    /// <summary>Four unsigned normalized channels with sRGB color encoding.</summary>
    Rgba8UnormSrgb,
    /// <summary>Four linear unsigned normalized channels in blue, green, red, alpha order.</summary>
    Bgra8Unorm,
    /// <summary>One unsigned normalized alpha channel.</summary>
    A8Unorm
}
