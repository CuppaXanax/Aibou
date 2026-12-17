using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Builds fillable paths from centerlines with per-sample ink widths.</summary>
public static class VectorInkOutline
{
    private const float MiterLimit = 4f;

    /// <summary>Creates a fillable outline using the same width at every flattened centerline sample.</summary>
    public static DrawingPath Create(DrawingPath centerline, float width, float tolerance = 0.25f, DrawingLineCap lineCap = DrawingLineCap.Butt)
    {
        ArgumentNullException.ThrowIfNull(centerline);
        ValidateToleranceAndCap(tolerance, lineCap);
        ValidateWidth(width);
        DrawingContour[] contours = DrawingPathFlattener.Flatten(centerline, tolerance);
        int pointCount = 0;
        foreach (DrawingContour contour in contours)
        {
            pointCount = checked(pointCount + contour.Span.Length);
        }

        float[] widths = new float[pointCount];
        Array.Fill(widths, width);
        return Create(centerline, widths, tolerance, lineCap);
    }

    /// <summary>
    /// Creates a fillable outline. Widths are full stroke widths, in flattened contour order;
    /// a closed contour's repeated final start point also requires a width.
    /// </summary>
    public static DrawingPath Create(DrawingPath centerline, ReadOnlySpan<float> widths, float tolerance = 0.25f, DrawingLineCap lineCap = DrawingLineCap.Butt)
    {
        ArgumentNullException.ThrowIfNull(centerline);
        ValidateToleranceAndCap(tolerance, lineCap);
        DrawingContour[] contours = DrawingPathFlattener.Flatten(centerline, tolerance);
        int requiredWidths = 0;
        foreach (DrawingContour contour in contours)
        {
            requiredWidths = checked(requiredWidths + contour.Span.Length);
        }

        if (widths.Length != requiredWidths)
        {
            throw new ArgumentException($"Expected one width per flattened centerline point ({requiredWidths}).", nameof(widths));
        }

        foreach (float width in widths)
        {
            ValidateWidth(width);
        }

        DrawingPathBuilder builder = new() { FillRule = DrawingFillRule.NonZero };
        int widthIndex = 0;
        foreach (DrawingContour contour in contours)
        {
            ReadOnlySpan<Vector2> sourcePoints = contour.Span;
            if (sourcePoints.Length == 0)
            {
                continue;
            }

            List<InkPoint> points = [];
            for (int i = 0; i < sourcePoints.Length; i++)
            {
                InkPoint point = new(sourcePoints[i], widths[widthIndex + i] * 0.5f);
                if (points.Count > 0 && points[^1].Position == point.Position)
                {
                    InkPoint previous = points[^1];
                    points[^1] = previous with { Radius = (previous.Radius + point.Radius) * 0.5f };
                }
                else
                {
                    points.Add(point);
                }
            }
            widthIndex += sourcePoints.Length;

            bool closed = contour.IsClosed;
            if (closed && points.Count > 1 && points[0].Position == points[^1].Position)
            {
                if (MathF.Abs(points[0].Radius - points[^1].Radius) > 1e-4f)
                {
                    throw new ArgumentException("The widths at a closed contour seam must match.", nameof(widths));
                }
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count < (closed ? 3 : 2))
            {
                continue;
            }

            Vector2[] left = Offset(points, closed, 1);
            Vector2[] right = Offset(points, closed, -1);
            if (closed)
            {
                double leftArea = SignedArea(left);
                double rightArea = SignedArea(right);
                bool leftIsOuter = Math.Abs(leftArea) >= Math.Abs(rightArea);
                AddClosed(builder, left, desiredPositiveArea: leftIsOuter);
                AddClosed(builder, right, desiredPositiveArea: !leftIsOuter);
                continue;
            }

            Vector2 firstTangent = Vector2.Normalize(points[1].Position - points[0].Position);
            Vector2 lastTangent = Vector2.Normalize(points[^1].Position - points[^2].Position);
            if (lineCap == DrawingLineCap.Square)
            {
                left[0] -= firstTangent * points[0].Radius;
                right[0] -= firstTangent * points[0].Radius;
                left[^1] += lastTangent * points[^1].Radius;
                right[^1] += lastTangent * points[^1].Radius;
            }

            List<Vector2> polygon = new(left.Length + right.Length + (lineCap == DrawingLineCap.Round ? 16 : 0));
            polygon.AddRange(left);
            if (lineCap == DrawingLineCap.Round)
            {
                AppendCap(polygon, points[^1].Position, points[^1].Radius, left[^1], right[^1], clockwise: true);
            }
            else
            {
                polygon.Add(right[^1]);
            }
            for (int i = right.Length - 2; i >= 0; i--)
            {
                polygon.Add(right[i]);
            }
            if (lineCap == DrawingLineCap.Round)
            {
                AppendCap(polygon, points[0].Position, points[0].Radius, right[0], left[0], clockwise: true);
            }
            AddClosed(builder, polygon.ToArray(), desiredPositiveArea: true);
        }

        return builder.Build();
    }

    private static Vector2[] Offset(List<InkPoint> points, bool closed, float side)
    {
        Vector2[] result = new Vector2[points.Count];
        for (int i = 0; i < points.Count; i++)
        {
            Vector2 previous = points[i].Position;
            Vector2 next = points[i].Position;
            if (i > 0)
            {
                previous = Vector2.Normalize(points[i].Position - points[i - 1].Position);
            }
            else if (closed)
            {
                previous = Vector2.Normalize(points[i].Position - points[^1].Position);
            }

            if (i + 1 < points.Count)
            {
                next = Vector2.Normalize(points[i + 1].Position - points[i].Position);
            }
            else if (closed)
            {
                next = Vector2.Normalize(points[0].Position - points[i].Position);
            }

            if (!closed && i == 0)
            {
                Vector2 normal = new(-next.Y, next.X);
                result[i] = points[i].Position + normal * (side * points[i].Radius);
                continue;
            }
            if (!closed && i == points.Count - 1)
            {
                Vector2 normal = new(-previous.Y, previous.X);
                result[i] = points[i].Position + normal * (side * points[i].Radius);
                continue;
            }

            Vector2 previousNormal = new Vector2(-previous.Y, previous.X) * side;
            Vector2 nextNormal = new Vector2(-next.Y, next.X) * side;
            Vector2 miter = previousNormal + nextNormal;
            float miterLengthSquared = miter.LengthSquared();
            if (miterLengthSquared <= 1e-10f)
            {
                result[i] = points[i].Position + nextNormal * points[i].Radius;
                continue;
            }

            miter /= MathF.Sqrt(miterLengthSquared);
            float denominator = Vector2.Dot(miter, nextNormal);
            if (MathF.Abs(denominator) <= 1e-5f)
            {
                result[i] = points[i].Position + nextNormal * points[i].Radius;
                continue;
            }

            float offset = Math.Clamp(points[i].Radius / denominator, -points[i].Radius * MiterLimit, points[i].Radius * MiterLimit);
            result[i] = points[i].Position + miter * offset;
        }
        return result;
    }

    private static void AppendCap(List<Vector2> polygon, Vector2 center, float radius, Vector2 start, Vector2 end, bool clockwise)
    {
        float startAngle = MathF.Atan2(start.Y - center.Y, start.X - center.X);
        float sweep = clockwise ? -MathF.PI : MathF.PI;
        const int steps = 8;
        for (int step = 1; step <= steps; step++)
        {
            float angle = startAngle + sweep * step / steps;
            polygon.Add(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius);
        }
        polygon[^1] = end;
    }

    private static void AddClosed(DrawingPathBuilder builder, Vector2[] points, bool desiredPositiveArea)
    {
        if (points.Length < 3 || Math.Abs(SignedArea(points)) <= 1e-10)
        {
            return;
        }

        bool reverse = (SignedArea(points) > 0) != desiredPositiveArea;
        if (!reverse)
        {
            builder.MoveTo(points[0]);
            for (int i = 1; i < points.Length; i++)
            {
                builder.LineTo(points[i]);
            }
        }
        else
        {
            builder.MoveTo(points[^1]);
            for (int i = points.Length - 2; i >= 0; i--)
            {
                builder.LineTo(points[i]);
            }
        }
        builder.Close();
    }

    private static double SignedArea(ReadOnlySpan<Vector2> points)
    {
        double area = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 a = points[i], b = points[(i + 1) % points.Length];
            area += (double)a.X * b.Y - (double)b.X * a.Y;
        }
        return area * 0.5;
    }

    private static void ValidateToleranceAndCap(float tolerance, DrawingLineCap lineCap)
    {
        if (!float.IsFinite(tolerance) || tolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance));
        }
        if (lineCap is < DrawingLineCap.Butt or > DrawingLineCap.Square)
        {
            throw new ArgumentOutOfRangeException(nameof(lineCap));
        }
    }

    private static void ValidateWidth(float width)
    {
        if (!float.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Ink widths must be finite and positive.");
        }
    }

    private readonly record struct InkPoint(Vector2 Position, float Radius);
}
