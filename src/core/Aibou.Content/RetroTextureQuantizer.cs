using Aibou.Content.Assets;

namespace Aibou.Content;

/// <summary>
/// Converts RGBA8 texture pixels to the RGB555 color precision of early 3D consoles.
/// </summary>
public static class RetroTextureQuantizer
{
    private static ReadOnlySpan<byte> Bayer4x4 =>
    [
        0, 8, 2, 10,
        12, 4, 14, 6,
        3, 11, 1, 9,
        15, 7, 13, 5
    ];

    /// <summary>
    /// Quantizes the color channels of an RGBA8 texture without changing its alpha.
    /// </summary>
    /// <param name="texture">The texture whose pixels are updated.</param>
    /// <param name="dither">Whether to apply a 4 by 4 ordered dither in texture space.</param>
    public static void QuantizeRgb555(AibouTexture texture, bool dither = false)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (dither)
        {
            if (texture.Width == 0 || texture.Height == 0 ||
                (ulong)texture.Width * texture.Height * 4 != (ulong)texture.RgbaPixels.Length)
                throw new ArgumentException("Dithered RGBA8 texture dimensions do not match its pixel data.", nameof(texture));
            Quantize(texture.RgbaPixels, (int)texture.Width);
        }
        else
            QuantizeRgb555(texture.RgbaPixels);
    }

    /// <summary>
    /// Quantizes interleaved RGBA8 pixels to five-bit red, green, and blue channels.
    /// </summary>
    /// <param name="rgba8Pixels">Interleaved pixels whose length is divisible by four.</param>
    /// <param name="dither">Whether to apply a 4 by 4 ordered dither in pixel order.</param>
    public static void QuantizeRgb555(Span<byte> rgba8Pixels, bool dither = false)
    {
        if (rgba8Pixels.Length % 4 != 0)
            throw new ArgumentException("RGBA8 pixels must contain four bytes per pixel.", nameof(rgba8Pixels));
        Quantize(rgba8Pixels, dither ? 4 : 0);
    }

    private static void Quantize(Span<byte> pixels, int width)
    {
        for (int i = 0; i < pixels.Length / 4; i++)
        {
            int threshold = width == 0 ? 8 : Bayer4x4[((i / width) & 3) * 4 + ((i % width) & 3)];
            for (int channel = 0; channel < 3; channel++)
            {
                int fiveBit = Math.Clamp((pixels[i * 4 + channel] * 31 + threshold * 16) / 255, 0, 31);
                pixels[i * 4 + channel] = (byte)((fiveBit * 255 + 15) / 31);
            }
        }
    }
}
