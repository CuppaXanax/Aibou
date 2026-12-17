using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Creates editable vector paths from tightly packed binary raster masks.</summary>
public static partial class VectorRasterTrace
{
    /// <summary>Reconstructs smooth closed ink outlines from a row-major binary mask in pixel-edge coordinates.</summary>
    /// <remarks>Filters raster stair steps before fitting cubic curves. This is approximate; use
    /// <see cref="TraceBoundaries"/> for exact pixels, small lettering or hard corners.</remarks>
    public static DrawingPath TraceSmoothBoundaries(ReadOnlySpan<byte> inkMask, int width, int height)
    {
        DrawingPath edges = TraceBoundaries(inkMask, width, height);
        DrawingPathBuilder outline = new() { FillRule = edges.FillRule };
        foreach (var contour in edges.Contours)
        {
            var points = contour.Span[..^1];
            // Filter around the closed seam as well. Shrink the support on small details and
            // limit displacement at tight turns so a narrow stroke doesn't lose its end cap.
            int radius = Math.Min(7, points.Length / 8);
            for (int i = 0; i < points.Length; i++)
            {
                // Cancel the leading curvature bias with a second, wider triangular filter.
                Vector2 delta = radius == 0 ? default :
                    (4 * Offset(points, i, radius) - Offset(points, i, radius * 2 + 1)) / 3;
                Vector2 point = points[i] + delta / MathF.Max(1, delta.Length() / .85f);
                if (i == 0)
                {
                    outline.MoveTo(point);
                }
                else
                {
                    outline.LineTo(point);
                }
            }
            outline.Close();
        }
        return FitCubics(outline.Build(), .25f);

        static Vector2 Offset(ReadOnlySpan<Vector2> points, int i, int radius)
        {
            Vector2 sum = default;
            for (int j = 1; j <= radius; j++)
            {
                Vector2 before = points[(i + points.Length - j) % points.Length];
                Vector2 after = points[(i + j) % points.Length];
                sum += (before - points[i] + (after - points[i])) * (radius + 1 - j);
            }
            return sum / ((radius + 1) * (radius + 1));
        }
    }

    /// <summary>
    /// Traces all ink boundaries into a single path whose even-odd fill preserves holes.
    /// Coordinates are pixel-space edges with the origin at the top-left.
    /// </summary>
    /// <param name="inkMask">Row-major mask; every nonzero byte is ink.</param>
    /// <param name="width">Mask width in pixels.</param>
    /// <param name="height">Mask height in pixels.</param>
    /// <param name="simplificationTolerance">Optional pixel-space tolerance; zero retains every raster edge.</param>
    /// <returns>A path containing all closed boundaries and holes.</returns>
    public static DrawingPath TraceBoundaries(
        ReadOnlySpan<byte> inkMask,
        int width,
        int height,
        float simplificationTolerance = 0)
    {
        VectorInkMaskValidation.Validate(inkMask, width, height);
        ValidateTolerance(simplificationTolerance, nameof(simplificationTolerance));

        List<RasterEdge> edges = [];
        Dictionary<long, int> edgeByStartAndDirection = [];
        int rowStart = 0;
        for (int y = 0; y < height; y++, rowStart += width)
        {
            for (int x = 0; x < width; x++)
            {
                int index = rowStart + x;
                if (inkMask[index] == 0)
                {
                    continue;
                }

                if (y == 0 || inkMask[index - width] == 0)
                {
                    AddEdge(x, y, x + 1, y, 0);
                }
                if (x == width - 1 || inkMask[index + 1] == 0)
                {
                    AddEdge(x + 1, y, x + 1, y + 1, 1);
                }
                if (y == height - 1 || inkMask[index + width] == 0)
                {
                    AddEdge(x + 1, y + 1, x, y + 1, 2);
                }
                if (x == 0 || inkMask[index - 1] == 0)
                {
                    AddEdge(x, y + 1, x, y, 3);
                }
            }
        }

        DrawingPathBuilder builder = new() { FillRule = DrawingFillRule.EvenOdd };
        bool[] visited = new bool[edges.Count];
        for (int startEdge = 0; startEdge < edges.Count; startEdge++)
        {
            if (visited[startEdge])
            {
                continue;
            }

            RasterEdge first = edges[startEdge];
            builder.MoveTo(new Vector2(first.StartX, first.StartY));
            int currentEdge = startEdge;
            while (!visited[currentEdge])
            {
                visited[currentEdge] = true;
                RasterEdge edge = edges[currentEdge];
                builder.LineTo(new Vector2(edge.EndX, edge.EndY));

                int nextEdge = FindNextEdge(edge);
                if (nextEdge < 0 || nextEdge == startEdge)
                {
                    builder.Close();
                    break;
                }

                currentEdge = nextEdge;
            }
        }

        DrawingPath traced = builder.Build();
        return simplificationTolerance > 0
            ? Simplify(traced, simplificationTolerance)
            : traced;

        void AddEdge(int startX, int startY, int endX, int endY, int direction)
        {
            int edgeIndex = edges.Count;
            edges.Add(new(startX, startY, endX, endY, direction));
            edgeByStartAndDirection.Add(EncodeEdgeKey(startX, startY, direction, width), edgeIndex);
        }

        int FindNextEdge(RasterEdge edge)
        {
            // Prefer a right turn at diagonal contacts so 4-connected ink islands stay separate.
            int direction = edge.Direction;
            int right = (direction + 1) & 3;
            int straight = direction;
            int left = (direction + 3) & 3;
            int reverse = (direction + 2) & 3;
            long vertex = EncodeVertex(edge.EndX, edge.EndY, width);
            if (edgeByStartAndDirection.TryGetValue((vertex << 2) | (uint)right, out int next) ||
                edgeByStartAndDirection.TryGetValue((vertex << 2) | (uint)straight, out next) ||
                edgeByStartAndDirection.TryGetValue((vertex << 2) | (uint)left, out next) ||
                edgeByStartAndDirection.TryGetValue((vertex << 2) | (uint)reverse, out next))
            {
                return next;
            }

            return -1;
        }
    }

    /// <summary>
    /// Thins ink into deterministic 8-connected centerline polylines. Returned points are pixel
    /// centers, and branch junctions are shared endpoints between adjacent paths.
    /// </summary>
    /// <param name="inkMask">Row-major mask; every nonzero byte is ink.</param>
    /// <param name="width">Mask width in pixels.</param>
    /// <param name="height">Mask height in pixels.</param>
    /// <param name="simplificationTolerance">Optional pixel-space tolerance applied to each polyline.</param>
    /// <returns>Open paths for branches and closed paths for skeleton loops.</returns>
    public static DrawingPath[] TraceCenterlines(
        ReadOnlySpan<byte> inkMask,
        int width,
        int height,
        float simplificationTolerance = 0)
    {
        VectorInkMaskValidation.Validate(inkMask, width, height);
        ValidateTolerance(simplificationTolerance, nameof(simplificationTolerance));
        byte[] skeleton = Thin(inkMask, width, height, out int skeletonWidth, out int skeletonHeight);
        int[] degrees = new int[skeleton.Length];
        for (int index = 0; index < skeleton.Length; index++)
        {
            if (skeleton[index] == 0)
            {
                continue;
            }

            degrees[index] = CountNeighbors(skeleton, skeletonWidth, skeletonHeight, index);
        }

        HashSet<long> visitedEdges = [];
        List<DrawingPath> paths = [];
        for (int index = 0; index < skeleton.Length; index++)
        {
            if (skeleton[index] == 0 || degrees[index] == 2)
            {
                continue;
            }

            if (degrees[index] == 0)
            {
                AddPath([index], false);
                continue;
            }

            VisitNeighbors(index, skeleton, skeletonWidth, skeletonHeight, neighbor =>
            {
                long edgeKey = EncodeUndirectedEdge(index, neighbor);
                if (visitedEdges.Contains(edgeKey))
                {
                    return;
                }

                List<int> points = [index];
                int previous = index;
                int current = neighbor;
                visitedEdges.Add(edgeKey);
                while (true)
                {
                    points.Add(current);
                    if (degrees[current] != 2)
                    {
                        break;
                    }

                    int next = FindUnvisitedNeighbor(current, previous, skeleton, skeletonWidth, skeletonHeight, visitedEdges);
                    if (next < 0)
                    {
                        break;
                    }

                    visitedEdges.Add(EncodeUndirectedEdge(current, next));
                    previous = current;
                    current = next;
                }

                AddPath(points, false);
            });
        }

        for (int index = 0; index < skeleton.Length; index++)
        {
            if (skeleton[index] == 0)
            {
                continue;
            }

            int firstNeighbor = FindUnvisitedNeighbor(index, -1, skeleton, skeletonWidth, skeletonHeight, visitedEdges);
            if (firstNeighbor < 0)
            {
                continue;
            }

            List<int> points = [index];
            int previous = index;
            int current = firstNeighbor;
            bool closed = false;
            while (true)
            {
                visitedEdges.Add(EncodeUndirectedEdge(previous, current));
                if (current == index)
                {
                    closed = true;
                    break;
                }

                points.Add(current);
                int next = FindUnvisitedNeighbor(current, previous, skeleton, skeletonWidth, skeletonHeight, visitedEdges);
                if (next < 0)
                {
                    break;
                }

                previous = current;
                current = next;
            }

            AddPath(points, closed);
        }

        return paths.ToArray();

        void AddPath(List<int> pixelIndices, bool closed)
        {
            DrawingPathBuilder builder = new();
            int first = pixelIndices[0];
            builder.MoveTo(PixelCenter(first, skeletonWidth));
            for (int i = 1; i < pixelIndices.Count; i++)
            {
                builder.LineTo(PixelCenter(pixelIndices[i], skeletonWidth));
            }

            if (closed)
            {
                builder.Close();
            }

            DrawingPath path = builder.Build();
            paths.Add(simplificationTolerance > 0
                ? Simplify(path, simplificationTolerance)
                : path);
        }
    }

    /// <summary>Simplifies every contour in a path using a pixel-space Ramer-Douglas-Peucker tolerance.</summary>
    /// <param name="path">Path to simplify.</param>
    /// <param name="tolerance">Maximum simplification tolerance; must be finite and nonnegative.</param>
    /// <returns>A path with the same fill rule and contour closure.</returns>
    public static DrawingPath Simplify(DrawingPath path, float tolerance)
    {
        ArgumentNullException.ThrowIfNull(path);
        ValidateTolerance(tolerance, nameof(tolerance));
        if (tolerance == 0)
        {
            return path;
        }

        DrawingPathBuilder builder = new() { FillRule = path.FillRule };
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, MathF.Max(0.001f, tolerance * 0.1f)))
        {
            Vector2[] source = contour.Span.ToArray();
            if (contour.IsClosed && source.Length > 1 && source[^1] == source[0])
            {
                Array.Resize(ref source, source.Length - 1);
            }

            if (source.Length == 0)
            {
                continue;
            }

            List<Vector2> simplified = contour.IsClosed
                ? SimplifyClosed(source, tolerance)
                : SimplifyOpen(source, tolerance);
            builder.MoveTo(simplified[0]);
            for (int i = 1; i < simplified.Count; i++)
            {
                builder.LineTo(simplified[i]);
            }

            if (contour.IsClosed)
            {
                builder.Close();
            }
        }

        return builder.Build();
    }

    internal static void ValidateTolerance(float tolerance, string parameterName)
    {
        if (!float.IsFinite(tolerance) || tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Tolerance must be finite and nonnegative.");
        }
    }

    private static long EncodeVertex(int x, int y, int width) => (long)y * ((long)width + 1) + x;

    private static long EncodeEdgeKey(int x, int y, int direction, int width) =>
        (EncodeVertex(x, y, width) << 2) | (uint)direction;

    private static long EncodeUndirectedEdge(int first, int second)
    {
        int low = Math.Min(first, second);
        int high = Math.Max(first, second);
        return ((long)low << 32) | (uint)high;
    }

    private static int CountNeighbors(byte[] skeleton, int width, int height, int index)
    {
        int x = index % width;
        int y = index / width;
        int count = 0;
        for (int dy = -1; dy <= 1; dy++)
        {
            int ny = y + dy;
            if ((uint)ny >= (uint)height)
            {
                continue;
            }

            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx;
                if ((dx != 0 || dy != 0) && (uint)nx < (uint)width && skeleton[ny * width + nx] != 0)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static int FindUnvisitedNeighbor(
        int index,
        int previous,
        byte[] skeleton,
        int width,
        int height,
        HashSet<long> visitedEdges)
    {
        int x = index % width;
        int y = index / width;
        for (int dy = -1; dy <= 1; dy++)
        {
            int ny = y + dy;
            if ((uint)ny >= (uint)height)
            {
                continue;
            }

            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx;
                if ((dx == 0 && dy == 0) || (uint)nx >= (uint)width)
                {
                    continue;
                }

                int neighbor = ny * width + nx;
                if (neighbor != previous &&
                    skeleton[neighbor] != 0 &&
                    !visitedEdges.Contains(EncodeUndirectedEdge(index, neighbor)))
                {
                    return neighbor;
                }
            }
        }

        return -1;
    }

    private static void VisitNeighbors(int index, byte[] skeleton, int width, int height, Action<int> visitor)
    {
        int x = index % width;
        int y = index / width;
        for (int dy = -1; dy <= 1; dy++)
        {
            int ny = y + dy;
            if ((uint)ny >= (uint)height)
            {
                continue;
            }

            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx;
                if ((dx != 0 || dy != 0) && (uint)nx < (uint)width && skeleton[ny * width + nx] != 0)
                {
                    visitor(ny * width + nx);
                }
            }
        }
    }

    private static Vector2 PixelCenter(int index, int width) =>
        new(index % width + 0.5f, index / width + 0.5f);

    private readonly record struct RasterEdge(int StartX, int StartY, int EndX, int EndY, int Direction);
}
