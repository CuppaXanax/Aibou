namespace Aibou.Drawing;

/// <summary>Operation encoded in a drawing path.</summary>
public enum DrawingPathVerb
{
    /// <summary>Starts a contour.</summary>
    MoveTo,
    /// <summary>Adds a line.</summary>
    LineTo,
    /// <summary>Adds a quadratic curve.</summary>
    QuadTo,
    /// <summary>Adds a cubic curve.</summary>
    CubicTo,
    /// <summary>Closes a contour.</summary>
    Close
}
