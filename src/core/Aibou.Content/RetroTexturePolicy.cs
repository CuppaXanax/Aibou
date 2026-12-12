namespace Aibou.Content;

/// <summary>RGB555 precision policy for content textures.</summary>
public enum RetroTexturePolicy
{
    /// <summary>Preserve original texture colors.</summary>
    None = 0,
    /// <summary>Quantize to five bits per color channel.</summary>
    Rgb555 = 1,
    /// <summary>Apply ordered dithering before RGB555 quantization.</summary>
    Rgb555Dithered = 2,
    /// <summary>Quantize RGB555 and threshold alpha to one bit.</summary>
    Rgb555Stp1BitAlpha = 3
}
