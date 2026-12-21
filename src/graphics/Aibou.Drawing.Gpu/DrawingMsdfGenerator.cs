using System.Numerics;

namespace Aibou.Drawing.Gpu;

/// <summary>Generates multichannel signed-distance glyph rasters for GPU text rendering.</summary>
public static class DrawingMsdfGenerator
{
    private const float CanonicalFontSize = 48f;
    private const float DistanceRange = 4f;
    private const float CurveTolerance = 0.05f;
    private const int Padding = 4;
    private const int MaximumDimension = 4096;

    /// <summary>Generates a canonical 48-pixel-per-em multichannel distance raster for a glyph.</summary>
    /// <param name="face">The font face that supplies the glyph outline.</param>
    /// <param name="glyphId">The face-local glyph identifier.</param>
    /// <param name="variations">The variation coordinates applied when supported by the font face.</param>
    /// <returns>A top-left-origin RGBA8 MSDF raster, or <see langword="null"/> when the glyph has no supported outline.</returns>
    public static DrawingGlyphRaster? Generate(IDrawingFontFace face, uint glyphId, DrawingFontVariations variations)
    {
        ArgumentNullException.ThrowIfNull(face);
        ArgumentNullException.ThrowIfNull(variations);

        DrawingPathBuilder builder = new();
        bool hasOutline = face is IDrawingVariableFontFace variable
            ? variable.TryGetGlyphOutline(glyphId, CanonicalFontSize, variations, builder)
            : face.TryGetGlyphOutline(glyphId, CanonicalFontSize, builder);
        if (!hasOutline)
        {
            return null;
        }

        DrawingGlyphMetrics metrics = face is IDrawingVariableFontFace variableFace
            ? variableFace.GetGlyphMetrics(glyphId, CanonicalFontSize, variations)
            : face.GetGlyphMetrics(glyphId, CanonicalFontSize);
        DrawingPath path = builder.Build();
        if (path.FillRule is not (DrawingFillRule.NonZero or DrawingFillRule.EvenOdd))
        {
            return null;
        }

        DrawingContour[] contours = DrawingPathFlattener.Flatten(path, CurveTolerance);
        List<DistanceEdge> edges = [];
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (DrawingContour contour in contours)
        {
            ReadOnlySpan<Vector2> points = contour.Span;
            if (!contour.IsClosed || points.Length < 4 || points[0] != points[^1])
            {
                return null;
            }

            for (int i = 0; i < points.Length - 1; i++)
            {
                Vector2 point = points[i];
                if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
                {
                    return null;
                }

                minX = MathF.Min(minX, point.X);
                minY = MathF.Min(minY, point.Y);
                maxX = MathF.Max(maxX, point.X);
                maxY = MathF.Max(maxY, point.Y);
            }

            AddColoredEdges(points, edges);
        }

        if (edges.Count == 0 || !float.IsFinite(minX) || !float.IsFinite(minY) ||
            !float.IsFinite(maxX) || !float.IsFinite(maxY))
        {
            return null;
        }

        float leftValue = MathF.Floor(minX) - Padding;
        float topValue = MathF.Floor(minY) - Padding;
        float rightValue = MathF.Ceiling(maxX) + Padding;
        float bottomValue = MathF.Ceiling(maxY) + Padding;
        if (leftValue < int.MinValue || topValue < int.MinValue ||
            rightValue > int.MaxValue || bottomValue > int.MaxValue)
        {
            return null;
        }

        int left = (int)leftValue;
        int top = (int)topValue;
        int width = (int)rightValue - left;
        int height = (int)bottomValue - top;
        if (width <= 0 || height <= 0 || width > MaximumDimension || height > MaximumDimension)
        {
            return null;
        }

        int stride;
        byte[] pixels;
        try
        {
            stride = checked(width * 4);
            pixels = new byte[checked(stride * height)];
        }
        catch (OverflowException)
        {
            return null;
        }

        DistanceEdge[] edgeArray = edges.ToArray();
        for (int y = 0; y < height; y++)
        {
            float sampleY = top + y + 0.5f;
            int row = y * stride;
            for (int x = 0; x < width; x++)
            {
                float sampleX = left + x + 0.5f;
                Vector2 sample = new(sampleX, sampleY);
                float overallDistanceSquared = float.PositiveInfinity;
                float redDistanceSquared = float.PositiveInfinity;
                float greenDistanceSquared = float.PositiveInfinity;
                float blueDistanceSquared = float.PositiveInfinity;
                foreach (DistanceEdge edge in edgeArray)
                {
                    float distanceSquared = DistanceSquared(sample, edge.Start, edge.End);
                    if (distanceSquared < overallDistanceSquared)
                    {
                        overallDistanceSquared = distanceSquared;
                    }

                    if ((edge.Color & 1) != 0 && distanceSquared < redDistanceSquared)
                    {
                        redDistanceSquared = distanceSquared;
                    }

                    if ((edge.Color & 2) != 0 && distanceSquared < greenDistanceSquared)
                    {
                        greenDistanceSquared = distanceSquared;
                    }

                    if ((edge.Color & 4) != 0 && distanceSquared < blueDistanceSquared)
                    {
                        blueDistanceSquared = distanceSquared;
                    }
                }

                float sign = IsInside(sampleX, sampleY, contours, path.FillRule) ? 1f : -1f;
                int pixel = row + x * 4;
                pixels[pixel] = EncodeDistance(MathF.Sqrt(float.IsFinite(redDistanceSquared) ? redDistanceSquared : overallDistanceSquared), sign);
                pixels[pixel + 1] = EncodeDistance(MathF.Sqrt(float.IsFinite(greenDistanceSquared) ? greenDistanceSquared : overallDistanceSquared), sign);
                pixels[pixel + 2] = EncodeDistance(MathF.Sqrt(float.IsFinite(blueDistanceSquared) ? blueDistanceSquared : overallDistanceSquared), sign);
                pixels[pixel + 3] = 255;
            }
        }

        DrawingGlyphRasterInfo info = new(width, height, stride, DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Straight, new Vector2(left, top), metrics);
        return new DrawingGlyphRaster(pixels, info);
    }

    private static void AddColoredEdges(ReadOnlySpan<Vector2> points, List<DistanceEdge> edges)
    {
        int segmentCount = points.Length - 1;
        Span<int> corners = segmentCount <= 256 ? stackalloc int[segmentCount] : new int[segmentCount];
        int cornerCount = 0;
        for (int i = 0; i < segmentCount; i++)
        {
            Vector2 previous = points[(i + segmentCount - 1) % segmentCount];
            Vector2 current = points[i];
            Vector2 next = points[(i + 1) % segmentCount];
            Vector2 incoming = Vector2.Normalize(current - previous);
            Vector2 outgoing = Vector2.Normalize(next - current);
            if (Vector2.Dot(incoming, outgoing) < 0.8f)
            {
                corners[cornerCount++] = i;
            }
        }

        if (cornerCount < 2)
        {
            for (int i = 0; i < segmentCount; i++)
            {
                AppendEdge(points, segmentCount, i, 1 << (i * 3 / segmentCount), edges);
            }
            return;
        }

        for (int corner = 0; corner < cornerCount; corner++)
        {
            int start = corners[corner];
            int end = corners[(corner + 1) % cornerCount];
            int color = cornerCount == 2 ? (corner == 0 ? 3 : 6) : 1 << (corner % 3);
            int segment = start;
            do
            {
                AppendEdge(points, segmentCount, segment, color, edges);
                segment = (segment + 1) % segmentCount;
            }
            while (segment != end);
        }
    }

    private static void AppendEdge(ReadOnlySpan<Vector2> points, int segmentCount, int index, int color, List<DistanceEdge> edges)
    {
        Vector2 start = points[index];
        Vector2 end = points[(index + 1) % segmentCount];
        if (start != end)
        {
            edges.Add(new DistanceEdge(start, end, color));
        }
    }

    private static bool IsInside(float x, float y, DrawingContour[] contours, DrawingFillRule fillRule)
    {
        int winding = 0;
        bool odd = false;
        foreach (DrawingContour contour in contours)
        {
            ReadOnlySpan<Vector2> points = contour.Span;
            for (int i = 0; i < points.Length - 1; i++)
            {
                Vector2 start = points[i];
                Vector2 end = points[i + 1];
                if ((start.Y > y) == (end.Y > y))
                {
                    continue;
                }

                float crossingX = start.X + (y - start.Y) * (end.X - start.X) / (end.Y - start.Y);
                if (crossingX > x)
                {
                    odd = !odd;
                    winding += end.Y > start.Y ? 1 : -1;
                }
            }
        }

        return fillRule == DrawingFillRule.EvenOdd ? odd : winding != 0;
    }

    private static float DistanceSquared(Vector2 point, Vector2 start, Vector2 end)
    {
        Vector2 segment = end - start;
        float lengthSquared = Vector2.Dot(segment, segment);
        float t = lengthSquared > 0
            ? Math.Clamp(Vector2.Dot(point - start, segment) / lengthSquared, 0, 1)
            : 0;
        Vector2 delta = point - (start + t * segment);
        return Vector2.Dot(delta, delta);
    }

    private static byte EncodeDistance(float distance, float sign)
    {
        float encoded = Math.Clamp(0.5f + sign * MathF.Min(distance, DistanceRange) / (DistanceRange * 2f), 0, 1);
        return (byte)MathF.Round(encoded * 255f);
    }

    private readonly record struct DistanceEdge(Vector2 Start, Vector2 End, int Color);
}
