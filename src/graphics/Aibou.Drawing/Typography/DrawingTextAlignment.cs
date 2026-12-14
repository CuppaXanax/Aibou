namespace Aibou.Drawing;

/// <summary>Horizontal alignment of measured text.</summary>
public enum DrawingTextAlignment
{
    /// <summary>Aligns at the leading edge.</summary>
    Start,
    /// <summary>Aligns at the left edge.</summary>
    Left = Start,
    /// <summary>Centers within the line.</summary>
    Center,
    /// <summary>Aligns at the trailing edge.</summary>
    End,
    /// <summary>Aligns at the right edge.</summary>
    Right = End,
    /// <summary>Expands spacing to fill the line.</summary>
    Justified
}
