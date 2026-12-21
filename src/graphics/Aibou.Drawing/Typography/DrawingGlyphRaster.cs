namespace Aibou.Drawing;

/// <summary>A read-only glyph raster and its layout metadata.</summary>
public readonly struct DrawingGlyphRaster
{
    /// <summary>Creates a raster view.</summary>
    public DrawingGlyphRaster(ReadOnlyMemory<byte> pixels, DrawingGlyphRasterInfo info)
    {
        if (pixels.Length < info.RequiredByteLength)
        {
            throw new ArgumentException("The pixel buffer is smaller than the raster metadata requires.", nameof(pixels));
        }

        Pixels = pixels;
        Info = info;
    }

    /// <summary>Gets stable pixel memory, with rows top-to-bottom and channels in <see cref="DrawingGlyphRasterInfo.PixelFormat"/> order.</summary>
    public ReadOnlyMemory<byte> Pixels { get; }
    /// <summary>Gets the raster metadata.</summary>
    public DrawingGlyphRasterInfo Info { get; }
}
