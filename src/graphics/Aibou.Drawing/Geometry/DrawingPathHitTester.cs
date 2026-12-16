using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Performs CPU point-in-path and point-to-stroke tests.</summary>
public static class DrawingPathHitTester
{
    /// <summary>Tests path fill containment, with an optional boundary tolerance.</summary>
    public static bool HitTestFill(DrawingPath path, Vector2 point, float tolerance = 0)
    {
        tolerance = MathF.Max(0, tolerance);
        if (!path.Bounds.Inflate(tolerance).Contains(point))
        {
            return false;
        }

        int winding = 0;
        bool odd = false;
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, MathF.Max(tolerance, .1f)))
        {
            ReadOnlySpan<Vector2> p = contour.Span;
            int edgeCount = Math.Max(0, p.Length - 1) + (!contour.IsClosed && p.Length > 2 ? 1 : 0);
            for (int i = 0; i < edgeCount; i++)
            {
                Vector2 a = p[i], b = i == p.Length - 1 ? p[0] : p[i + 1];
                if (DistanceToSegment(point, a, b) <= tolerance)
                {
                    return true;
                }

                if ((a.Y <= point.Y && b.Y > point.Y) || (a.Y > point.Y && b.Y <= point.Y))
                {
                    float x = a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                    if (x > point.X)
                    {
                        odd = !odd;
                        winding += b.Y > a.Y ? 1 : -1;
                    }
                }
            }
        }
        return path.FillRule == DrawingFillRule.EvenOdd ? odd : winding != 0;
    }
    /// <summary>Tests whether a point lies within a stroked path.</summary>
    public static bool HitTestStroke(DrawingPath path, Vector2 point, in DrawingStrokeStyle style, float tolerance = 0)
    {
        float threshold = MathF.Max(0, style.Width / 2 + tolerance);
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path))
        {
            ReadOnlySpan<Vector2> p = contour.Span;
            for (int i = 1; i < p.Length; i++)
            {
                Vector2 a = p[i - 1], b = p[i];
                Vector2 d = b - a;
                float len2 = d.LengthSquared();
                if (len2 <= 0)
                {
                    continue;
                }

                float t = Vector2.Dot(point - a, d) / len2;
                bool openStart = i == 1 && !contour.IsClosed;
                bool openEnd = i == p.Length - 1 && !contour.IsClosed;
                float extension = style.LineCap == DrawingLineCap.Square ? threshold / MathF.Sqrt(len2) : 0;
                if (t < 0 && openStart && style.LineCap == DrawingLineCap.Round)
                {
                    if (Vector2.Distance(point, a) <= threshold)
                    {
                        return true;
                    }
                    continue;
                }
                if (t > 1 && openEnd && style.LineCap == DrawingLineCap.Round)
                {
                    if (Vector2.Distance(point, b) <= threshold)
                    {
                        return true;
                    }
                    continue;
                }
                if (t >= -extension && t <= 1 + extension && DistanceToSegment(point, a, b) <= threshold)
                {
                    return true;
                }
            }
            if (style.LineJoin == DrawingLineJoin.Round)
            {
                for (int i = 1; i < p.Length - 1; i++)
                {
                    if (Vector2.Distance(point, p[i]) <= threshold)
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }
    internal static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 d = b - a;
        float l = d.LengthSquared();
        return Vector2.Distance(p, a + d * (l <= 0 ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / l, 0, 1)));
    }
}
