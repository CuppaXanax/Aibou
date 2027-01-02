using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Converts curves into line contours using adaptive subdivision.</summary>
public static class DrawingPathFlattener
{
    /// <summary>Flattens a path at the specified maximum curve deviation.</summary>
    public static DrawingContour[] Flatten(DrawingPath path, float tolerance = 0.25f)
    {
        ArgumentNullException.ThrowIfNull(path);
        tolerance = MathF.Max(tolerance, 0.001f);
        List<DrawingContour> result = [];
        List<Vector2> contour = [];
        int pi = 0;
        Vector2 current = default, start = default;
        bool closed = false;
        foreach (DrawingPathVerb verb in path.Verbs.Span)
        {
            switch (verb)
            {
                case DrawingPathVerb.MoveTo:
                    Flush();
                    current = start = path.Points.Span[pi++];
                    contour.Add(current);
                    break;
                case DrawingPathVerb.LineTo:
                    if (contour.Count == 0)
                    {
                        contour.Add(current);
                    }

                    current = path.Points.Span[pi++];
                    // Tangent rounded corners have a zero-length intervening edge. Duplicate
                    // vertices can prevent the ear clipper from triangulating the centre.
                    if (contour[^1] != current)
                    {
                        contour.Add(current);
                    }
                    break;
                case DrawingPathVerb.QuadTo:
                    {
                        if (contour.Count == 0)
                        {
                            contour.Add(current);
                        }

                        Vector2 c = path.Points.Span[pi++], e = path.Points.Span[pi++];
                        FlattenQuad(current, c, e, tolerance, contour, 0);
                        current = e;
                        break;
                    }
                case DrawingPathVerb.CubicTo:
                    {
                        if (contour.Count == 0)
                        {
                            contour.Add(current);
                        }

                        Vector2 c1 = path.Points.Span[pi++], c2 = path.Points.Span[pi++], e = path.Points.Span[pi++];
                        FlattenCubic(current, c1, c2, e, tolerance, contour, 0);
                        current = e;
                        break;
                    }
                case DrawingPathVerb.Close:
                    if (contour.Count > 0 && contour[^1] != start)
                    {
                        contour.Add(start);
                    }

                    current = start;
                    closed = true;
                    Flush();
                    break;
            }
        }
        Flush();
        return result.ToArray();

        void Flush()
        {
            if (contour.Count > 0)
            {
                result.Add(new DrawingContour(contour.ToArray(), closed));
            }
            contour.Clear();
            closed = false;
        }
    }

    private static void FlattenQuad(Vector2 start, Vector2 control, Vector2 end, float tolerance, List<Vector2> output, int depth)
    {
        if (depth >= 16 || DrawingPathHitTester.DistanceToSegment(control, start, end) <= tolerance)
        {
            output.Add(end);
            return;
        }
        Vector2 a = (start + control) * .5f, b = (control + end) * .5f, mid = (a + b) * .5f;
        FlattenQuad(start, a, mid, tolerance, output, depth + 1);
        FlattenQuad(mid, b, end, tolerance, output, depth + 1);
    }

    private static void FlattenCubic(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, float tolerance, List<Vector2> output, int depth)
    {
        float flatness = MathF.Max(DrawingPathHitTester.DistanceToSegment(control1, start, end), DrawingPathHitTester.DistanceToSegment(control2, start, end));
        if (depth >= 16 || flatness <= tolerance)
        {
            output.Add(end);
            return;
        }
        Vector2 a = (start + control1) * .5f, b = (control1 + control2) * .5f, c = (control2 + end) * .5f;
        Vector2 d = (a + b) * .5f, e = (b + c) * .5f, mid = (d + e) * .5f;
        FlattenCubic(start, a, d, mid, tolerance, output, depth + 1);
        FlattenCubic(mid, e, c, end, tolerance, output, depth + 1);
    }
}
