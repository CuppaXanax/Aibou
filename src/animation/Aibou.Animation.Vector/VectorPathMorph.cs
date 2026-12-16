using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Topology-checked interpolation between two compatible Bézier paths.</summary>
public sealed class VectorPathMorph
{
    private readonly DrawingPath _start;
    private readonly Vector2[] _pointDeltas;

    /// <summary>Creates a morph and rejects differing path verbs, point counts, or fill rules.</summary>
    public VectorPathMorph(DrawingPath start, DrawingPath end, float startTime = 0, float endTime = 1)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(end);
        if (!float.IsFinite(startTime) || !float.IsFinite(endTime) || startTime < 0 || endTime <= startTime)
        {
            throw new ArgumentOutOfRangeException(nameof(startTime), "Morph time range must be finite, non-negative, and non-empty.");
        }

        if (start.FillRule != end.FillRule || !start.Verbs.Span.SequenceEqual(end.Verbs.Span) ||
            start.Points.Length != end.Points.Length)
        {
            throw new ArgumentException("Bezier morph endpoints must have identical verbs, point counts, and fill rules.", nameof(end));
        }

        _start = start;
        StartTime = startTime;
        EndTime = endTime;
        _pointDeltas = new Vector2[start.Points.Length];
        ReadOnlySpan<Vector2> from = start.Points.Span;
        ReadOnlySpan<Vector2> to = end.Points.Span;
        for (int i = 0; i < from.Length; i++)
        {
            _pointDeltas[i] = to[i] - from[i];
        }
    }

    /// <summary>Morph start time in seconds.</summary>
    public float StartTime { get; }
    /// <summary>Morph end time in seconds.</summary>
    public float EndTime { get; }

    /// <summary>Creates an authoring-time interpolated immutable path at the specified time.</summary>
    /// <remarks>Path creation allocates. Movies prepare bounded immutable samples at the owning symbol's frame rate.</remarks>
    public DrawingPath Sample(float time)
    {
        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }

        float amount = Math.Clamp((time - StartTime) / (EndTime - StartTime), 0, 1);
        DrawingPathBuilder builder = new() { FillRule = _start.FillRule };
        ReadOnlySpan<DrawingPathVerb> verbs = _start.Verbs.Span;
        ReadOnlySpan<Vector2> points = _start.Points.Span;
        int point = 0;
        for (int i = 0; i < verbs.Length; i++)
        {
            switch (verbs[i])
            {
                case DrawingPathVerb.MoveTo:
                    builder.MoveTo(Interpolate(points[point++], point - 1, amount));
                    break;
                case DrawingPathVerb.LineTo:
                    builder.LineTo(Interpolate(points[point++], point - 1, amount));
                    break;
                case DrawingPathVerb.QuadTo:
                    {
                        Vector2 control = Interpolate(points[point++], point - 1, amount);
                        Vector2 end = Interpolate(points[point++], point - 1, amount);
                        builder.QuadTo(control, end);
                        break;
                    }
                case DrawingPathVerb.CubicTo:
                    {
                        Vector2 control1 = Interpolate(points[point++], point - 1, amount);
                        Vector2 control2 = Interpolate(points[point++], point - 1, amount);
                        Vector2 end = Interpolate(points[point++], point - 1, amount);
                        builder.CubicTo(control1, control2, end);
                        break;
                    }
                case DrawingPathVerb.Close:
                    builder.Close();
                    break;
            }
        }

        return builder.Build();

        Vector2 Interpolate(Vector2 value, int index, float t) => value + _pointDeltas[index] * t;
    }
}
