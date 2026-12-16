using System.Numerics;

namespace Aibou.Drawing;

/// <summary>A flattened path contour.</summary>
public sealed class DrawingContour
{
    private readonly Vector2[] _points;
    /// <summary>Creates a flattened contour.</summary>
    public DrawingContour(Vector2[] points, bool isClosed)
    {
        _points = points;
        IsClosed = isClosed;
    }
    /// <summary>Gets the contour points.</summary>
    public ReadOnlyMemory<Vector2> Points => _points;
    /// <summary>Gets contour points as a span.</summary>
    public ReadOnlySpan<Vector2> Span => _points;
    /// <summary>Gets whether the contour is closed.</summary>
    public bool IsClosed { get; }
}
