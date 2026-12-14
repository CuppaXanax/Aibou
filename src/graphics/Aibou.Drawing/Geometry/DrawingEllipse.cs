using System.Numerics;

namespace Aibou.Drawing;

/// <summary>An ellipse described by its center and radii.</summary>
public readonly struct DrawingEllipse(Vector2 center, float radiusX, float radiusY)
{
    /// <summary>Gets the ellipse center.</summary>
    public readonly Vector2 Center = center;
    /// <summary>Gets the horizontal radius.</summary>
    public readonly float RadiusX = radiusX;
    /// <summary>Gets the vertical radius.</summary>
    public readonly float RadiusY = radiusY;
}
