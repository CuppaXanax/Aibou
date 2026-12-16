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
    /// Quantizes RGBA8 color channels, optionally thresholding alpha for PS1-style STP.
    /// </summary>
    /// <param name="texture">The texture whose pixels are updated.</param>
    /// <param name="dither">Whether to apply a 4 by 4 ordered dither in texture space.</param>
    /// <param name="oneBitAlpha">Whether alpha is thresholded to zero or 255.</param>
    public static void QuantizeRgb555(AibouTexture texture, bool dither = false, bool oneBitAlpha = false)
    {
        ArgumentNullException.ThrowIfNull(texture);
        if (dither)
        {
            if (texture.Width == 0 || texture.Height == 0 ||
                (ulong)texture.Width * texture.Height * 4 != (ulong)texture.RgbaPixels.Length)
            {
                throw new ArgumentException("Dithered RGBA8 texture dimensions do not match its pixel data.", nameof(texture));
            }

            QuantizeRgb555(texture.RgbaPixels, checked((int)texture.Width), dither: true, oneBitAlpha);
        }
        else
        {
            QuantizeRgb555(texture.RgbaPixels, dither: false, oneBitAlpha);
        }
    }

    /// <summary>
    /// Quantizes interleaved RGBA8 pixels to five-bit red, green, and blue channels.
    /// </summary>
    /// <param name="rgba8Pixels">Interleaved pixels whose length is divisible by four.</param>
    /// <param name="dither">Dithering requires the overload accepting an explicit row width.</param>
    /// <param name="oneBitAlpha">Whether to threshold alpha at 128.</param>
    public static void QuantizeRgb555(Span<byte> rgba8Pixels, bool dither = false, bool oneBitAlpha = false)
    {
        if (dither)
        {
            throw new ArgumentException("Dithered spans require an explicit texture width.", nameof(dither));
        }

        QuantizeRgb555(rgba8Pixels, 0, false, oneBitAlpha);
    }

    /// <summary>Quantizes a row-major RGBA8 span using its actual row width.</summary>
    /// <param name="rgba8Pixels">Interleaved pixels.</param>
    /// <param name="width">Texture width in pixels, required for dithering.</param>
    /// <param name="dither">Whether to apply a 4 by 4 ordered dither in texture space.</param>
    /// <param name="oneBitAlpha">Whether to threshold alpha at 128.</param>
    public static void QuantizeRgb555(Span<byte> rgba8Pixels, int width, bool dither = false, bool oneBitAlpha = false)
    {
        if (rgba8Pixels.Length % 4 != 0)
        {
            throw new ArgumentException("RGBA8 pixels must contain four bytes per pixel.", nameof(rgba8Pixels));
        }

        if (dither && (width <= 0 || rgba8Pixels.Length / 4 % width != 0))
        {
            throw new ArgumentException("Dithered RGBA8 rows require a positive matching width.", nameof(width));
        }

        Quantize(rgba8Pixels, dither ? width : 0, oneBitAlpha);
    }

    private static void Quantize(Span<byte> pixels, int width, bool oneBitAlpha)
    {
        for (int i = 0; i < pixels.Length / 4; i++)
        {
            int threshold = width == 0 ? 8 : Bayer4x4[((i / width) & 3) * 4 + ((i % width) & 3)];
            for (int channel = 0; channel < 3; channel++)
            {
                int fiveBit = Math.Clamp((pixels[i * 4 + channel] * 31 + threshold * 16) / 255, 0, 31);
                pixels[i * 4 + channel] = (byte)((fiveBit * 255 + 15) / 31);
            }
            if (oneBitAlpha)
            {
                pixels[i * 4 + 3] = pixels[i * 4 + 3] >= 128 ? (byte)255 : (byte)0;
            }
        }
    }
}
