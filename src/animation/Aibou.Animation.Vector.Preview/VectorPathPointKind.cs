namespace Aibou.Animation.Vector;

/// <summary>Classification of an encoded vector path point.</summary>
public enum VectorPathPointKind
{
    /// <summary>A contour start or segment endpoint.</summary>
    Anchor,
    /// <summary>A quadratic or cubic Bézier control point.</summary>
    Control
}
