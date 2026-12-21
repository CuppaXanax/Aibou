namespace Aibou.Drawing;

/// <summary>Optional glyph rasterization entry point for a font face.</summary>
/// <remarks>
/// Successful raster results own stable pixel memory: implementations must not mutate or recycle its backing
/// storage while the returned <see cref="DrawingGlyphRaster"/> is reachable. Pixels are top-to-bottom, use the
/// requested <see cref="DrawingPixelFormat"/> channel order and <see cref="DrawingAlphaMode"/> representation, and
/// follow <see cref="DrawingGlyphRasterInfo.RowStrideBytes"/>. Stride, raster origin, and scaled metrics are result
/// metadata, not request keys. A false result returns a default raster and does not indicate an error.
/// </remarks>
public interface IDrawingRasterFontFace : IDrawingFontFace, IDrawingFontRasterCapabilities
{
    /// <summary>Rasterizes a glyph for a requested pixel format, hinting mode, variation, and fractional origin.</summary>
    bool TryRasterizeGlyph(
        uint glyphId,
        float fontSize,
        DrawingGlyphCacheVariant variant,
        out DrawingGlyphRaster raster);
}
