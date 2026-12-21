namespace Aibou.Drawing;

/// <summary>Advertised glyph rasterization features.</summary>
[Flags]
public enum DrawingFontRasterCapabilities
{
    /// <summary>No optional raster capabilities are advertised.</summary>
    None = 0,
    /// <summary>Hinted rasterization is supported.</summary>
    Hinting = 1,
    /// <summary>Grayscale coverage rasterization is supported.</summary>
    GrayscaleCoverage = 2,
    /// <summary>Premultiplied-color glyph rasterization is supported.</summary>
    PremultipliedColor = 4
}
