namespace Aibou.Drawing;

/// <summary>A rectangle with independently specified corner radii.</summary>
public readonly struct DrawingRoundedRect(DrawingRect rect, float radiusX, float radiusY)
{
    /// <summary>Gets the rectangle bounds.</summary>
    public readonly DrawingRect Rect = rect;
    /// <summary>Gets the horizontal corner radius.</summary>
    public readonly float RadiusX = radiusX;
    /// <summary>Gets the vertical corner radius.</summary>
    public readonly float RadiusY = radiusY;
}
