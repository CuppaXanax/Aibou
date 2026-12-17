using System.Numerics;

namespace Aibou.Animation.Vector;

/// <summary>An anchor or control point with its encoded point and verb indices.</summary>
public readonly struct VectorPathPoint(int pointIndex, int verbIndex, Vector2 position, VectorPathPointKind kind)
{
    /// <summary>Gets the index of the point in the encoded path point sequence.</summary>
    public int PointIndex { get; } = pointIndex;
    /// <summary>Gets the index of the verb that consumed this point.</summary>
    public int VerbIndex { get; } = verbIndex;
    /// <summary>Gets the point position in path coordinates.</summary>
    public Vector2 Position { get; } = position;
    /// <summary>Gets whether this is an on-curve anchor or a Bézier control point.</summary>
    public VectorPathPointKind Kind { get; } = kind;
}
