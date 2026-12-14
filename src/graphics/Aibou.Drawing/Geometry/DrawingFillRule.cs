namespace Aibou.Drawing;

/// <summary>Determines how contour winding defines a path's interior.</summary>
public enum DrawingFillRule
{
    /// <summary>Nonzero winding defines the interior.</summary>
    NonZero,
    /// <summary>Odd crossing count defines the interior.</summary>
    EvenOdd
}
