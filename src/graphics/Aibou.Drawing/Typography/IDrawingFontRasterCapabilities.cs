namespace Aibou.Drawing;

/// <summary>Optional rasterization capabilities exposed by a font face.</summary>
public interface IDrawingFontRasterCapabilities
{
    /// <summary>Gets the rasterization features supported by this face.</summary>
    DrawingFontRasterCapabilities RasterCapabilities { get; }
}
