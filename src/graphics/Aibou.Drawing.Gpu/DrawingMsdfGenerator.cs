using System.Numerics;

namespace Aibou.Drawing.Gpu;

/// <summary>Generates multichannel signed-distance glyph rasters for GPU text rendering.</summary>
public static class DrawingMsdfGenerator
{
    private const float CanonicalFontSize = 48f;
    private const float DistanceRange = 4f;
    private const float CurveTolerance = 0.05f;
    private const float EndpointProbeDistance = 0.001f;
    private const float PseudoDistanceExtensionRatio = 2f;
    private const int Padding = 4;
    private const int MaximumDimension = 4096;
    private const int ChannelCount = 3;
    private const int RedGreenPair = 3;
    private const int GreenBluePair = 6;
    private const int BlueRedPair = 5;
    private const float IntersectionTolerance = 0.00001f;
    private static readonly int[] ChannelPairs = [RedGreenPair, GreenBluePair, BlueRedPair];
    private const int MaximumPathVerbs = 8192;
    private const int MaximumOutlineEdges = 4096;
    private const int MaximumSplitsPerEdge = 256;
    private const int MaximumBoundaryEdges = 16384;
    private const long MaximumIntersectionTests = 4_000_000;
    private const long MaximumRasterEdgeWork = 100_000_000;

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
        if (path.FillRule is not (DrawingFillRule.NonZero or DrawingFillRule.EvenOdd) ||
            path.Verbs.Length > MaximumPathVerbs ||
            !HasRasterizableBounds(path.Bounds))
        {
            return null;
        }

        DrawingContour[] contours = DrawingPathFlattener.Flatten(path, CurveTolerance);
        List<RawEdge> outlineEdges = [];
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (DrawingContour contour in contours)
        {
            ReadOnlySpan<Vector2> points = contour.Span;
            if (!contour.IsClosed || points.Length < 4 || points[0] != points[^1])
            {
                return null;
            }

            if ((long)outlineEdges.Count + points.Length - 1 > MaximumOutlineEdges)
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

            AddColoredEdges(points, outlineEdges);
        }

        if (outlineEdges.Count == 0 || !float.IsFinite(minX) || !float.IsFinite(minY) ||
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

        if ((long)outlineEdges.Count * outlineEdges.Count > MaximumIntersectionTests ||
            !TryBuildBoundaryEdges(outlineEdges, contours, path.FillRule, out List<DistanceEdge> edges) ||
            edges.Count == 0)
        {
            return null;
        }

        long pixelCount = (long)width * height;
        if (pixelCount * (edges.Count + (long)outlineEdges.Count) > MaximumRasterEdgeWork)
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
                bool pixelInside = IsInside(sample, contours, path.FillRule);
                float sign = pixelInside ? 1f : -1f;
                float overallDistanceSquared = float.PositiveInfinity;
                float redDistance = float.PositiveInfinity;
                float greenDistance = float.PositiveInfinity;
                float blueDistance = float.PositiveInfinity;
                foreach (DistanceEdge edge in edgeArray)
                {
                    float projection = Vector2.Dot(sample - edge.Start, edge.Direction);
                    float clampedProjection = Math.Clamp(projection, 0, edge.Length);
                    Vector2 nearest = edge.Start + edge.Direction * clampedProjection;
                    Vector2 delta = sample - nearest;
                    float distanceSquared = Vector2.Dot(delta, delta);
                    if (distanceSquared < overallDistanceSquared)
                    {
                        overallDistanceSquared = distanceSquared;
                    }

                    float signedDistance = sign * MathF.Sqrt(distanceSquared);
                    if (edge.StartPseudoAllowed && projection < 0 && projection >= -DistanceRange * 2f)
                    {
                        signedDistance = ApplyEndpointPseudoDistance(
                            sample, edge.Start, edge.Direction, edge.InteriorLeft, -projection, signedDistance);
                    }
                    else if (edge.EndPseudoAllowed && projection > edge.Length && projection <= edge.Length + DistanceRange * 2f)
                    {
                        signedDistance = ApplyEndpointPseudoDistance(
                            sample, edge.End, edge.Direction, edge.InteriorLeft,
                            projection - edge.Length, signedDistance);
                    }

                    if ((edge.Color & 1) != 0)
                    {
                        redDistance = SelectChannelDistance(redDistance, signedDistance, pixelInside);
                    }

                    if ((edge.Color & 2) != 0)
                    {
                        greenDistance = SelectChannelDistance(greenDistance, signedDistance, pixelInside);
                    }

                    if ((edge.Color & 4) != 0)
                    {
                        blueDistance = SelectChannelDistance(blueDistance, signedDistance, pixelInside);
                    }
                }

                float fallbackDistance = (pixelInside ? 1f : -1f) * MathF.Sqrt(overallDistanceSquared);
                int pixel = row + x * 4;
                pixels[pixel] = EncodeDistance(float.IsFinite(redDistance) ? redDistance : fallbackDistance);
                pixels[pixel + 1] = EncodeDistance(float.IsFinite(greenDistance) ? greenDistance : fallbackDistance);
                pixels[pixel + 2] = EncodeDistance(float.IsFinite(blueDistance) ? blueDistance : fallbackDistance);
                pixels[pixel + 3] = 255;
            }
        }

        DrawingGlyphRasterInfo info = new(width, height, stride, DrawingPixelFormat.Rgba8Unorm,
            DrawingAlphaMode.Straight, new Vector2(left, top), metrics);
        return new DrawingGlyphRaster(pixels, info);
    }

    private static void AddColoredEdges(ReadOnlySpan<Vector2> points, List<RawEdge> edges)
    {
        int segmentCount = points.Length - 1;
        Span<int> corners = segmentCount <= 256 ? stackalloc int[segmentCount] : new int[segmentCount];
        Span<int> colors = segmentCount <= 256 ? stackalloc int[segmentCount] : new int[segmentCount];
        Span<bool> cornerVertices = segmentCount <= 256 ? stackalloc bool[segmentCount] : new bool[segmentCount];
        cornerVertices.Clear();
        int cornerCount = 0;
        for (int i = 0; i < segmentCount; i++)
        {
            Vector2 previous = points[(i + segmentCount - 1) % segmentCount];
            Vector2 current = points[i];
            Vector2 next = points[(i + 1) % segmentCount];
            Vector2 incoming = current - previous;
            Vector2 outgoing = next - current;
            float incomingLengthSquared = incoming.LengthSquared();
            float outgoingLengthSquared = outgoing.LengthSquared();
            if (incomingLengthSquared <= 1e-12f || outgoingLengthSquared <= 1e-12f)
            {
                continue;
            }

            float dot = Vector2.Dot(incoming, outgoing) / MathF.Sqrt(incomingLengthSquared * outgoingLengthSquared);
            if (dot < 0.8f)
            {
                corners[cornerCount++] = i;
                cornerVertices[i] = true;
            }
        }

        if (cornerCount == 0)
        {
            for (int i = 0; i < segmentCount; i++)
            {
                colors[i] = ChannelPairs[Math.Min(ChannelPairs.Length - 1, i * ChannelCount / segmentCount)];
            }
        }
        else if (cornerCount == 1)
        {
            int split = (corners[0] + segmentCount / 2) % segmentCount;
            SetSectionColors(colors, segmentCount, corners[0], split, RedGreenPair);
            SetSectionColors(colors, segmentCount, split, corners[0], GreenBluePair);
        }
        else
        {
            for (int corner = 0; corner < cornerCount; corner++)
            {
                int start = corners[corner];
                int end = corners[(corner + 1) % cornerCount];
                SetSectionColors(colors, segmentCount, start, end, GetSectionColor(corner, cornerCount));
            }
        }

        for (int i = 0; i < segmentCount; i++)
        {
            int previous = (i + segmentCount - 1) % segmentCount;
            int next = (i + 1) % segmentCount;
            bool startPseudoAllowed = cornerVertices[i] || colors[i] != colors[previous];
            bool endPseudoAllowed = cornerVertices[next] || colors[i] != colors[next];
            AppendRawEdge(points, segmentCount, i, colors[i], startPseudoAllowed, endPseudoAllowed, edges);
        }
    }

    private static int GetSectionColor(int index, int sectionCount)
    {
        int colorIndex = index % ChannelPairs.Length;
        if (sectionCount > 2 && sectionCount % ChannelPairs.Length == 1 && index == sectionCount - 1)
        {
            colorIndex = 1;
        }

        return ChannelPairs[colorIndex];
    }

    private static void SetSectionColors(Span<int> colors, int segmentCount, int start, int end, int color)
    {
        int segment = start;
        do
        {
            colors[segment] = color;
            segment = (segment + 1) % segmentCount;
        }
        while (segment != end);
    }

    private static void AppendRawEdge(
        ReadOnlySpan<Vector2> points,
        int segmentCount,
        int index,
        int color,
        bool startPseudoAllowed,
        bool endPseudoAllowed,
        List<RawEdge> edges)
    {
        Vector2 start = points[index];
        Vector2 end = points[(index + 1) % segmentCount];
        if (start != end)
        {
            edges.Add(new RawEdge(start, end, color, startPseudoAllowed, endPseudoAllowed));
        }
    }

    private static bool TryBuildBoundaryEdges(
        List<RawEdge> outlineEdges,
        DrawingContour[] contours,
        DrawingFillRule fillRule,
        out List<DistanceEdge> boundaries)
    {
        boundaries = [];
        if ((long)outlineEdges.Count * outlineEdges.Count > MaximumIntersectionTests)
        {
            return false;
        }

        List<float> splitPoints = [0, 1];
        for (int i = 0; i < outlineEdges.Count; i++)
        {
            RawEdge edge = outlineEdges[i];
            Vector2 direction = edge.End - edge.Start;
            float length = direction.Length();
            if (length <= 1e-6f)
            {
                continue;
            }

            splitPoints.Clear();
            splitPoints.Add(0);
            splitPoints.Add(1);
            for (int j = 0; j < outlineEdges.Count; j++)
            {
                if (i == j)
                {
                    continue;
                }

                AddIntersectionParameters(edge, outlineEdges[j], splitPoints);
                if (splitPoints.Count > MaximumSplitsPerEdge)
                {
                    return false;
                }
            }

            splitPoints.Sort();
            float previous = splitPoints[0];
            for (int split = 1; split < splitPoints.Count; split++)
            {
                float next = splitPoints[split];
                if (next - previous <= IntersectionTolerance)
                {
                    previous = next;
                    continue;
                }

                Vector2 start = Vector2.Lerp(edge.Start, edge.End, previous);
                Vector2 end = Vector2.Lerp(edge.Start, edge.End, next);
                Vector2 segment = end - start;
                float segmentLength = segment.Length();
                if (segmentLength > 1e-6f)
                {
                    Vector2 segmentDirection = segment / segmentLength;
                    Vector2 normal = new(-segmentDirection.Y, segmentDirection.X);
                    Vector2 midpoint = (start + end) * 0.5f;
                    float epsilon = MathF.Min(0.01f, segmentLength * 0.1f);
                    bool leftInside = IsInside(midpoint + normal * epsilon, contours, fillRule);
                    bool rightInside = IsInside(midpoint - normal * epsilon, contours, fillRule);
                    if (leftInside != rightInside)
                    {
                        if (boundaries.Count == MaximumBoundaryEdges)
                        {
                            return false;
                        }

                        Vector2 outsideNormal = leftInside
                            ? new Vector2(segmentDirection.Y, -segmentDirection.X)
                            : new Vector2(-segmentDirection.Y, segmentDirection.X);
                        bool splitAtStart = previous > IntersectionTolerance;
                        bool splitAtEnd = next < 1 - IntersectionTolerance;
                        bool startPseudoAllowed = (splitAtStart || edge.StartPseudoAllowed) && !IsInside(
                            start - segmentDirection * EndpointProbeDistance + outsideNormal * EndpointProbeDistance,
                            contours, fillRule);
                        bool endPseudoAllowed = (splitAtEnd || edge.EndPseudoAllowed) && !IsInside(
                            end + segmentDirection * EndpointProbeDistance + outsideNormal * EndpointProbeDistance,
                            contours, fillRule);
                        boundaries.Add(new DistanceEdge(start, end, segmentDirection, segmentLength,
                            edge.Color, leftInside, startPseudoAllowed, endPseudoAllowed));
                    }
                }

                previous = next;
            }
        }

        return true;
    }

    private static bool HasRasterizableBounds(DrawingRect bounds)
    {
        float right = bounds.X + bounds.Width;
        float bottom = bounds.Y + bounds.Height;
        if (!float.IsFinite(bounds.X) || !float.IsFinite(bounds.Y) ||
            !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height) ||
            bounds.Width < 0 || bounds.Height < 0 ||
            !float.IsFinite(right) || !float.IsFinite(bottom))
        {
            return false;
        }

        float leftValue = MathF.Floor(bounds.X) - Padding;
        float topValue = MathF.Floor(bounds.Y) - Padding;
        float rightValue = MathF.Ceiling(right) + Padding;
        float bottomValue = MathF.Ceiling(bottom) + Padding;
        return leftValue >= int.MinValue && topValue >= int.MinValue &&
            rightValue <= int.MaxValue && bottomValue <= int.MaxValue &&
            rightValue - leftValue <= MaximumDimension &&
            bottomValue - topValue <= MaximumDimension;
    }

    private static void AddIntersectionParameters(RawEdge first, RawEdge second, List<float> parameters)
    {
        Vector2 firstDirection = first.End - first.Start;
        Vector2 secondDirection = second.End - second.Start;
        float denominator = Cross(firstDirection, secondDirection);
        if (MathF.Abs(denominator) <= 1e-6f)
        {
            Vector2 collinearOffset = second.Start - first.Start;
            if (MathF.Abs(Cross(collinearOffset, firstDirection)) > 1e-6f)
            {
                return;
            }

            float firstLengthSquared = Vector2.Dot(firstDirection, firstDirection);
            float collinearStart = Vector2.Dot(collinearOffset, firstDirection) / firstLengthSquared;
            float collinearEnd = Vector2.Dot(second.End - first.Start, firstDirection) / firstLengthSquared;
            AddIfInterior(collinearStart, parameters);
            AddIfInterior(collinearEnd, parameters);
            return;
        }

        Vector2 offset = second.Start - first.Start;
        float firstParameter = Cross(offset, secondDirection) / denominator;
        float secondParameter = Cross(offset, firstDirection) / denominator;
        if (firstParameter >= -IntersectionTolerance && firstParameter <= 1 + IntersectionTolerance &&
            secondParameter >= -IntersectionTolerance && secondParameter <= 1 + IntersectionTolerance)
        {
            AddIfInterior(firstParameter, parameters);
        }
    }

    private static void AddIfInterior(float parameter, List<float> parameters)
    {
        if (parameter > IntersectionTolerance && parameter < 1 - IntersectionTolerance)
        {
            parameters.Add(parameter);
        }
    }

    private static bool IsInside(Vector2 point, DrawingContour[] contours, DrawingFillRule fillRule)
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
                if ((start.Y > point.Y) == (end.Y > point.Y))
                {
                    continue;
                }

                float crossingX = start.X + (point.Y - start.Y) * (end.X - start.X) / (end.Y - start.Y);
                if (crossingX > point.X)
                {
                    odd = !odd;
                    winding += end.Y > start.Y ? 1 : -1;
                }
            }
        }

        return fillRule == DrawingFillRule.EvenOdd ? odd : winding != 0;
    }

    private static float ApplyEndpointPseudoDistance(
        Vector2 point,
        Vector2 endpoint,
        Vector2 unitDirection,
        bool interiorLeft,
        float distancePastEndpoint,
        float signedDistance)
    {
        Vector2 delta = point - endpoint;
        float orientedPseudoDistance = Cross(unitDirection, delta) * (interiorLeft ? 1 : -1);
        return distancePastEndpoint <= MathF.Abs(orientedPseudoDistance) * PseudoDistanceExtensionRatio &&
            MathF.Abs(orientedPseudoDistance) < MathF.Abs(signedDistance)
            ? orientedPseudoDistance
            : signedDistance;
    }

    private static float SelectChannelDistance(float current, float candidate, bool inside)
    {
        bool currentMatchesInside = (current >= 0) == inside;
        bool candidateMatchesInside = (candidate >= 0) == inside;
        if (candidateMatchesInside != currentMatchesInside)
        {
            return candidateMatchesInside ? candidate : current;
        }

        return MathF.Abs(candidate) < MathF.Abs(current) ? candidate : current;
    }

    private static float Cross(Vector2 left, Vector2 right) => left.X * right.Y - left.Y * right.X;

    private static byte EncodeDistance(float signedDistance)
    {
        float encoded = Math.Clamp(0.5f + Math.Clamp(signedDistance, -DistanceRange, DistanceRange) /
            (DistanceRange * 2f), 0, 1);
        return (byte)MathF.Round(encoded * 255f);
    }

    private readonly record struct RawEdge(
        Vector2 Start,
        Vector2 End,
        int Color,
        bool StartPseudoAllowed,
        bool EndPseudoAllowed);

    private readonly record struct DistanceEdge(
        Vector2 Start,
        Vector2 End,
        Vector2 Direction,
        float Length,
        int Color,
        bool InteriorLeft,
        bool StartPseudoAllowed,
        bool EndPseudoAllowed);
}
