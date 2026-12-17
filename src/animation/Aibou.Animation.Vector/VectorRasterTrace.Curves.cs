using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

public static partial class VectorRasterTrace
{
    /// <summary>
    /// Fits cubic Bézier segments to every path contour using recursive least-squares fitting.
    /// </summary>
    /// <param name="path">Path whose flattened contours are fitted.</param>
    /// <param name="maximumError">Maximum allowed pixel-space sample error; must be finite and nonnegative.</param>
    /// <returns>A path with the same fill rule and contour closure.</returns>
    public static DrawingPath FitCubics(DrawingPath path, float maximumError)
    {
        ArgumentNullException.ThrowIfNull(path);
        ValidateTolerance(maximumError, nameof(maximumError));

        DrawingPathBuilder builder = new() { FillRule = path.FillRule };
        float flattenTolerance = MathF.Max(0.001f, maximumError * 0.1f);
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, flattenTolerance))
        {
            Vector2[] points = contour.Span.ToArray();
            if (contour.IsClosed && points.Length > 1 && points[^1] == points[0])
            {
                Array.Resize(ref points, points.Length - 1);
            }

            if (points.Length == 0)
            {
                continue;
            }

            builder.MoveTo(points[0]);
            if (contour.IsClosed && points.Length >= 3)
            {
                int farthest = FindFarthestPoint(points, 0);
                if (farthest > 0)
                {
                    Vector2[] firstArc = points[..(farthest + 1)];
                    Vector2[] secondArc = new Vector2[points.Length - farthest + 1];
                    Array.Copy(points, farthest, secondArc, 0, points.Length - farthest);
                    secondArc[^1] = points[0];
                    FitPolyline(builder, firstArc, maximumError);
                    FitPolyline(builder, secondArc, maximumError);
                }
                else
                {
                    for (int i = 1; i < points.Length; i++)
                    {
                        builder.LineTo(points[i]);
                    }
                }

                builder.Close();
            }
            else if (points.Length > 1)
            {
                FitPolyline(builder, points, maximumError);
                if (contour.IsClosed)
                {
                    builder.Close();
                }
            }
            else if (contour.IsClosed)
            {
                builder.Close();
            }
        }

        return builder.Build();
    }

    private static List<Vector2> SimplifyOpen(Vector2[] points, float tolerance)
    {
        if (points.Length <= 2)
        {
            return [.. points];
        }

        bool[] keep = new bool[points.Length];
        keep[0] = keep[^1] = true;
        List<(int Start, int End)> ranges = [(0, points.Length - 1)];
        float toleranceSquared = tolerance * tolerance;
        while (ranges.Count > 0)
        {
            (int start, int end) = ranges[^1];
            ranges.RemoveAt(ranges.Count - 1);
            int farthest = -1;
            float maximumDistanceSquared = toleranceSquared;
            for (int i = start + 1; i < end; i++)
            {
                float distanceSquared = DistanceSquaredToSegment(points[i], points[start], points[end]);
                if (distanceSquared > maximumDistanceSquared)
                {
                    maximumDistanceSquared = distanceSquared;
                    farthest = i;
                }
            }

            if (farthest >= 0)
            {
                keep[farthest] = true;
                ranges.Add((start, farthest));
                ranges.Add((farthest, end));
            }
        }

        List<Vector2> result = [];
        for (int i = 0; i < points.Length; i++)
        {
            if (keep[i])
            {
                result.Add(points[i]);
            }
        }

        return result;
    }

    private static List<Vector2> SimplifyClosed(Vector2[] points, float tolerance)
    {
        if (points.Length <= 3)
        {
            return [.. points];
        }

        int farthest = FindFarthestPoint(points, 0);
        if (farthest <= 0)
        {
            return [.. points];
        }

        Vector2[] firstArc = points[..(farthest + 1)];
        Vector2[] secondArc = new Vector2[points.Length - farthest + 1];
        Array.Copy(points, farthest, secondArc, 0, points.Length - farthest);
        secondArc[^1] = points[0];

        List<Vector2> first = SimplifyOpen(firstArc, tolerance);
        List<Vector2> second = SimplifyOpen(secondArc.ToArray(), tolerance);
        List<Vector2> result = [.. first];
        for (int i = 1; i < second.Count - 1; i++)
        {
            result.Add(second[i]);
        }

        return result.Count >= 3 ? result : [.. points];
    }

    private static int FindFarthestPoint(Vector2[] points, int start)
    {
        int farthest = start;
        float maximumDistanceSquared = 0;
        for (int i = 0; i < points.Length; i++)
        {
            float distanceSquared = Vector2.DistanceSquared(points[start], points[i]);
            if (distanceSquared > maximumDistanceSquared)
            {
                maximumDistanceSquared = distanceSquared;
                farthest = i;
            }
        }

        return farthest;
    }

    private static float DistanceSquaredToSegment(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 delta = end - start;
        float lengthSquared = delta.LengthSquared();
        if (lengthSquared <= 1e-12f)
        {
            return Vector2.DistanceSquared(point, start);
        }

        float t = Math.Clamp(Vector2.Dot(point - start, delta) / lengthSquared, 0, 1);
        return Vector2.DistanceSquared(point, start + delta * t);
    }

    private static void FitPolyline(DrawingPathBuilder builder, Vector2[] points, float maximumError)
    {
        if (points.Length < 2)
        {
            return;
        }

        FitRange(builder, points, 0, points.Length - 1, maximumError, 0);
    }

    private static void FitRange(
        DrawingPathBuilder builder,
        Vector2[] points,
        int first,
        int last,
        float maximumError,
        int depth)
    {
        Vector2 start = points[first];
        Vector2 end = points[last];
        if (last == first + 1)
        {
            Vector2 delta = end - start;
            builder.CubicTo(start + delta / 3, start + delta * (2f / 3), end);
            return;
        }

        float[] parameters = ChordParameters(points, first, last);
        Vector2 tangentStart = NormalizeOr(points[first + 1] - start, end - start);
        Vector2 tangentEnd = NormalizeOr(end - points[last - 1], end - start);
        FitCubic(points, first, last, parameters, tangentStart, tangentEnd, out Vector2 control1, out Vector2 control2);

        float maximumErrorSquared = maximumError * maximumError;
        float greatestDistanceSquared = 0;
        int split = -1;
        for (int i = first + 1; i < last; i++)
        {
            Vector2 fitted = EvaluateCubic(start, control1, control2, end, parameters[i - first]);
            float distanceSquared = Vector2.DistanceSquared(fitted, points[i]);
            if (distanceSquared > greatestDistanceSquared)
            {
                greatestDistanceSquared = distanceSquared;
                split = i;
            }
        }

        if (greatestDistanceSquared <= maximumErrorSquared || split < 0)
        {
            builder.CubicTo(control1, control2, end);
            return;
        }

        if (depth >= 16)
        {
            split = (first + last) / 2;
        }

        FitRange(builder, points, first, split, maximumError, depth + 1);
        FitRange(builder, points, split, last, maximumError, depth + 1);
    }

    private static float[] ChordParameters(Vector2[] points, int first, int last)
    {
        float[] parameters = new float[last - first + 1];
        for (int i = first + 1; i <= last; i++)
        {
            parameters[i - first] = parameters[i - first - 1] +
                Vector2.Distance(points[i - 1], points[i]);
        }

        float totalLength = parameters[^1];
        if (totalLength > 1e-6f)
        {
            for (int i = 1; i < parameters.Length; i++)
            {
                parameters[i] /= totalLength;
            }
        }
        else
        {
            for (int i = 1; i < parameters.Length; i++)
            {
                parameters[i] = (float)i / (parameters.Length - 1);
            }
        }

        return parameters;
    }

    private static void FitCubic(
        Vector2[] points,
        int first,
        int last,
        float[] parameters,
        Vector2 tangentStart,
        Vector2 tangentEnd,
        out Vector2 control1,
        out Vector2 control2)
    {
        Vector2 start = points[first];
        Vector2 end = points[last];
        double c00 = 0, c01 = 0, c11 = 0, x0 = 0, x1 = 0;
        for (int i = first + 1; i < last; i++)
        {
            double t = parameters[i - first];
            double oneMinusT = 1 - t;
            double b0 = 3 * oneMinusT * oneMinusT * t;
            double b1 = 3 * oneMinusT * t * t;
            Vector2 baseline = start * (float)(oneMinusT * oneMinusT * oneMinusT + b0) +
                end * (float)(t * t * t + b1);
            Vector2 residual = points[i] - baseline;
            Vector2 firstBasis = tangentStart * (float)b0;
            Vector2 secondBasis = -tangentEnd * (float)b1;
            c00 += Vector2.Dot(firstBasis, firstBasis);
            c01 += Vector2.Dot(firstBasis, secondBasis);
            c11 += Vector2.Dot(secondBasis, secondBasis);
            x0 += Vector2.Dot(firstBasis, residual);
            x1 += Vector2.Dot(secondBasis, residual);
        }

        double determinant = c00 * c11 - c01 * c01;
        float chordLength = Vector2.Distance(start, end);
        float fallback = chordLength / 3;
        float alpha1 = fallback;
        float alpha2 = fallback;
        if (Math.Abs(determinant) > 1e-12)
        {
            alpha1 = (float)((x0 * c11 - x1 * c01) / determinant);
            alpha2 = (float)((c00 * x1 - c01 * x0) / determinant);
        }

        if (!float.IsFinite(alpha1) || !float.IsFinite(alpha2) ||
            alpha1 <= 0 || alpha2 <= 0 ||
            alpha1 > chordLength * 4 || alpha2 > chordLength * 4)
        {
            alpha1 = alpha2 = fallback;
        }

        control1 = start + tangentStart * alpha1;
        control2 = end - tangentEnd * alpha2;
    }

    private static Vector2 EvaluateCubic(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, float t)
    {
        float oneMinusT = 1 - t;
        float a = oneMinusT * oneMinusT * oneMinusT;
        float b = 3 * oneMinusT * oneMinusT * t;
        float c = 3 * oneMinusT * t * t;
        float d = t * t * t;
        return start * a + control1 * b + control2 * c + end * d;
    }

    private static Vector2 NormalizeOr(Vector2 direction, Vector2 fallback)
    {
        float lengthSquared = direction.LengthSquared();
        if (lengthSquared > 1e-12f)
        {
            return direction / MathF.Sqrt(lengthSquared);
        }

        lengthSquared = fallback.LengthSquared();
        return lengthSquared > 1e-12f ? fallback / MathF.Sqrt(lengthSquared) : Vector2.UnitX;
    }
}
