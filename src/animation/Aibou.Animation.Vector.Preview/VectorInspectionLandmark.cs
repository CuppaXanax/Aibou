using System.Numerics;

namespace Aibou.Animation.Vector;

/// <summary>A named top-left-pixel landmark and optional Bézier handles.</summary>
public readonly struct VectorInspectionLandmark(
    string label,
    Vector2 position,
    Vector2? incomingControlPoint = null,
    Vector2? outgoingControlPoint = null)
{
    /// <summary>Gets the display label.</summary>
    public string Label { get; } = label;
    /// <summary>Gets the landmark's top-left-origin pixel position.</summary>
    public Vector2 Position { get; } = position;
    /// <summary>Gets an optional incoming control point.</summary>
    public Vector2? IncomingControlPoint { get; } = incomingControlPoint;
    /// <summary>Gets an optional outgoing control point.</summary>
    public Vector2? OutgoingControlPoint { get; } = outgoingControlPoint;
}
