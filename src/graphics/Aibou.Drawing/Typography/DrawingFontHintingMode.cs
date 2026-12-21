namespace Aibou.Drawing;

/// <summary>Hinting strength requested for a glyph raster.</summary>
public enum DrawingFontHintingMode
{
    /// <summary>Do not hint outlines.</summary>
    None,
    /// <summary>Apply light horizontal hinting.</summary>
    Light,
    /// <summary>Apply normal hinting.</summary>
    Normal,
    /// <summary>Apply full hinting.</summary>
    Full
}
