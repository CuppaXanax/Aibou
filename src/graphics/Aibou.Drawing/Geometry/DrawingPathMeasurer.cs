using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Measures flattened path lengths and samples positions along a path.</summary>
public sealed class DrawingPathMeasurer
{
    private readonly DrawingContour[] _contours;
    private readonly float[] _lengths;
    /// <summary>Creates a path measurer using the requested curve tolerance.</summary>
    public DrawingPathMeasurer(DrawingPath path, float tolerance = 0.25f)
    {
        _contours = DrawingPathFlattener.Flatten(path, tolerance);
        _lengths = new float[_contours.Length];
        for (int c = 0; c < _contours.Length; c++)
        {
            ReadOnlySpan<Vector2> points = _contours[c].Span;
            for (int i = 1; i < points.Length; i++)
            {
                _lengths[c] += Vector2.Distance(points[i - 1], points[i]);
            }
        }
        TotalLength = _lengths.Sum();
    }
    /// <summary>Gets the total length of all contours.</summary>
    public float TotalLength { get; }
    /// <summary>Gets individual contour lengths.</summary>
    public ReadOnlyMemory<float> ContourLengths => _lengths;
    /// <summary>Samples position and normalized tangent at a distance along the path.</summary>
    public bool SampleAtDistance(float distance, out Vector2 position, out Vector2 tangent)
    {
        position = tangent = default;
        if (TotalLength <= 0)
        {
            return false;
        }

        float remaining = Math.Clamp(distance, 0, TotalLength);
        for (int c = 0; c < _contours.Length; c++)
        {
            ReadOnlySpan<Vector2> p = _contours[c].Span;
            for (int i = 1; i < p.Length; i++)
            {
                Vector2 delta = p[i] - p[i - 1];
                float length = delta.Length();
                if (remaining <= length || (c == _contours.Length - 1 && i == p.Length - 1))
                {
                    tangent = length > 0 ? delta / length : Vector2.Zero;
                    position = p[i - 1] + tangent * Math.Clamp(remaining, 0, length);
                    return true;
                }
                remaining -= length;
            }
        }
        return false;
    }
    /// <summary>Samples position and tangent at normalized path distance.</summary>
    public bool SampleAtNormalized(float t, out Vector2 position, out Vector2 tangent) => SampleAtDistance(Math.Clamp(t, 0, 1) * TotalLength, out position, out tangent);
    /// <summary>Returns geometry between two distances along the path.</summary>
    public DrawingPath Trim(float startDist, float endDist)
    {
        float start = Math.Clamp(MathF.Min(startDist, endDist), 0, TotalLength), end = Math.Clamp(MathF.Max(startDist, endDist), 0, TotalLength);
        DrawingPathBuilder b = new();
        float cursor = 0;
        bool hasPrevious = false;
        Vector2 previous = default;
        foreach (DrawingContour contour in _contours)
        {
            ReadOnlySpan<Vector2> p = contour.Span;
            for (int i = 1; i < p.Length; i++)
            {
                Vector2 d = p[i] - p[i - 1];
                float len = d.Length(), next = cursor + len;
                float a = MathF.Max(start, cursor), z = MathF.Min(end, next);
                if (z > a && len > 0)
                {
                    Vector2 from = p[i - 1] + d * ((a - cursor) / len), to = p[i - 1] + d * ((z - cursor) / len);
                    if (!hasPrevious || Vector2.DistanceSquared(previous, from) > 1e-8f)
                    {
                        b.MoveTo(from);
                    }

                    b.LineTo(to);
                    previous = to;
                    hasPrevious = true;
                }
                cursor = next;
            }
        }
        return b.Build();
    }
}
