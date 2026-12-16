using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Immutable reusable geometry consisting of path verbs and points.</summary>
public sealed class DrawingPath
{
    private readonly DrawingPathVerb[] _verbs;
    private readonly Vector2[] _points;

    internal DrawingPath(DrawingPathVerb[] verbs, Vector2[] points, DrawingFillRule fillRule)
    {
        _verbs = verbs;
        _points = points;
        FillRule = fillRule;
        Bounds = ComputeBounds(points);
    }

    /// <summary>Gets the path fill rule.</summary>
    public DrawingFillRule FillRule { get; }
    /// <summary>Gets the bounds of all path points.</summary>
    public DrawingRect Bounds { get; }
    /// <summary>Gets flattened contours using the default curve tolerance.</summary>
    public DrawingContour[] Contours => DrawingPathFlattener.Flatten(this);
    /// <summary>Gets an immutable view of encoded path operations.</summary>
    public ReadOnlyMemory<DrawingPathVerb> Verbs => _verbs;
    /// <summary>Gets an immutable view of encoded path points.</summary>
    public ReadOnlyMemory<Vector2> Points => _points;
    internal ReadOnlySpan<DrawingPathVerb> VerbSpan => _verbs;
    internal ReadOnlySpan<Vector2> PointSpan => _points;

    /// <summary>Transforms all points by a 2D affine matrix.</summary>
    public DrawingPath Transform(Matrix3x2 transform)
    {
        Vector2[] points = new Vector2[_points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = Vector2.Transform(_points[i], transform);
        }

        return new DrawingPath((DrawingPathVerb[])_verbs.Clone(), points, FillRule);
    }

    /// <summary>Returns a path with each flattened contour traversed in reverse.</summary>
    public DrawingPath Reverse()
    {
        DrawingPathBuilder builder = new() { FillRule = FillRule };
        List<PathContour> contours = [];
        PathContour? active = null;
        Vector2 current = default;
        int pointIndex = 0;
        foreach (DrawingPathVerb verb in _verbs)
        {
            switch (verb)
            {
                case DrawingPathVerb.MoveTo:
                    FlushContour();
                    Vector2 start = _points[pointIndex++];
                    active = new PathContour(start);
                    current = start;
                    break;
                case DrawingPathVerb.LineTo:
                    {
                        Vector2 end = _points[pointIndex++];
                        active?.Segments.Add(new PathSegment(DrawingPathVerb.LineTo, current, end, default, default));
                        current = end;
                        break;
                    }
                case DrawingPathVerb.QuadTo:
                    {
                        Vector2 control = _points[pointIndex++], end = _points[pointIndex++];
                        active?.Segments.Add(new PathSegment(DrawingPathVerb.QuadTo, current, end, control, default));
                        current = end;
                        break;
                    }
                case DrawingPathVerb.CubicTo:
                    {
                        Vector2 control1 = _points[pointIndex++], control2 = _points[pointIndex++], end = _points[pointIndex++];
                        active?.Segments.Add(new PathSegment(DrawingPathVerb.CubicTo, current, end, control1, control2));
                        current = end;
                        break;
                    }
                case DrawingPathVerb.Close:
                    if (active is not null)
                    {
                        if (current != active.Start)
                        {
                            active.Segments.Add(new PathSegment(DrawingPathVerb.LineTo, current, active.Start, default, default));
                        }

                        active.IsClosed = true;
                        current = active.Start;
                    }
                    break;
            }
        }
        FlushContour();
        foreach (PathContour contour in contours)
        {
            if (contour.Segments.Count == 0)
            {
                continue;
            }

            builder.MoveTo(contour.IsClosed ? contour.Start : contour.Segments[^1].End);
            for (int i = contour.Segments.Count - 1; i >= 0; i--)
            {
                PathSegment segment = contour.Segments[i];
                switch (segment.Verb)
                {
                    case DrawingPathVerb.LineTo:
                        builder.LineTo(segment.Start);
                        break;
                    case DrawingPathVerb.QuadTo:
                        builder.QuadTo(segment.Control1, segment.Start);
                        break;
                    case DrawingPathVerb.CubicTo:
                        builder.CubicTo(segment.Control2, segment.Control1, segment.Start);
                        break;
                }
            }
            if (contour.IsClosed)
            {
                builder.Close();
            }
        }
        return builder.Build();

        void FlushContour()
        {
            if (active is not null)
            {
                contours.Add(active);
            }
            active = null;
        }
    }

    /// <summary>Creates a closed rectangular path.</summary>
    public static DrawingPath CreateRect(DrawingRect rect) => new DrawingPathBuilder().AddRect(rect).Build();
    /// <summary>Creates a rounded rectangle path.</summary>
    public static DrawingPath CreateRoundedRect(DrawingRoundedRect rect) => new DrawingPathBuilder().AddRoundedRect(rect).Build();
    /// <summary>Creates a circular path.</summary>
    public static DrawingPath CreateCircle(Vector2 center, float radius) => CreateEllipse(new DrawingEllipse(center, radius, radius));
    /// <summary>Creates an elliptical path.</summary>
    public static DrawingPath CreateEllipse(DrawingEllipse ellipse) => new DrawingPathBuilder().AddEllipse(ellipse).Build();
    /// <summary>Creates a closed polygon path.</summary>
    public static DrawingPath CreatePolygon(ReadOnlySpan<Vector2> points)
    {
        DrawingPathBuilder builder = new();
        if (points.Length > 0)
        {
            builder.MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++)
            {
                builder.LineTo(points[i]);
            }
            builder.Close();
        }
        return builder.Build();
    }
    /// <summary>Creates an open polyline path.</summary>
    public static DrawingPath CreatePolyline(ReadOnlySpan<Vector2> points)
    {
        DrawingPathBuilder builder = new();
        if (points.Length > 0)
        {
            builder.MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++)
            {
                builder.LineTo(points[i]);
            }
        }
        return builder.Build();
    }

    private static DrawingRect ComputeBounds(Vector2[] points)
    {
        if (points.Length == 0)
        {
            return default;
        }

        float minX = points[0].X, maxX = minX, minY = points[0].Y, maxY = minY;
        foreach (Vector2 p in points)
        {
            minX = MathF.Min(minX, p.X);
            minY = MathF.Min(minY, p.Y);
            maxX = MathF.Max(maxX, p.X);
            maxY = MathF.Max(maxY, p.Y);
        }
        return new(minX, minY, maxX - minX, maxY - minY);
    }

    private sealed class PathContour(Vector2 start)
    {
        public Vector2 Start { get; } = start;
        public List<PathSegment> Segments { get; } = [];
        public bool IsClosed { get; set; }
    }

    private readonly record struct PathSegment(DrawingPathVerb Verb, Vector2 Start, Vector2 End, Vector2 Control1, Vector2 Control2);
}
