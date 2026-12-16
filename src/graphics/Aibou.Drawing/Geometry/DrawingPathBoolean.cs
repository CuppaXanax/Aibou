using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Computes polygonal Boolean operations on flattened path contours.</summary>
public static class DrawingPathBoolean
{
    /// <summary>Combines two paths using the selected area operation.</summary>
    public static DrawingPath Combine(DrawingPath first, DrawingPath second, DrawingBooleanOp operation, float tolerance = 0.25f)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        FlattenedPath firstSet = Flatten(first, tolerance);
        FlattenedPath secondSet = Flatten(second, tolerance);
        List<Edge> a = firstSet.Edges, b = secondSet.Edges;
        float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
        foreach (Edge edge in a.Concat(b))
        {
            minX = MathF.Min(minX, MathF.Min(edge.A.X, edge.B.X));
            minY = MathF.Min(minY, MathF.Min(edge.A.Y, edge.B.Y));
            maxX = MathF.Max(maxX, MathF.Max(edge.A.X, edge.B.X));
            maxY = MathF.Max(maxY, MathF.Max(edge.A.Y, edge.B.Y));
        }
        float scale = float.IsFinite(minX) ? MathF.Max(maxX - minX, maxY - minY) : 0;
        float epsilon = MathF.Max(1e-4f, scale * 1e-5f);
        Dictionary<(long X, long Y), List<Vector2>> vertexCells = [];
        foreach (Edge ea in a)
        {
            foreach (Edge eb in b)
            {
                if (TryIntersection(ea, eb, epsilon))
                {
                    continue;
                }

                AddCollinearCuts(ea, eb, epsilon);
            }
        }

        List<(Vector2 A, Vector2 B)> segments = [];
        HashSet<SegmentKey> seen = [];
        AddEdges(a);
        AddEdges(b);
        DrawingPathBuilder builder = new() { FillRule = DrawingFillRule.NonZero };
        bool[] used = new bool[segments.Count];
        for (int i = 0; i < segments.Count; i++)
        {
            if (used[i])
            {
                continue;
            }

            List<Vector2> contour = [segments[i].A];
            Vector2 end = segments[i].B;
            used[i] = true;
            for (int guard = 0; guard < segments.Count + 1; guard++)
            {
                contour.Add(end);
                if (end == contour[0])
                {
                    break;
                }

                int next = -1;
                for (int j = 0; j < segments.Count; j++)
                {
                    if (!used[j] && segments[j].A == end)
                    {
                        next = j;
                        break;
                    }
                }

                if (next < 0)
                {
                    break;
                }

                used[next] = true;
                end = segments[next].B;
            }
            if (contour.Count >= 3 && contour[0] == contour[^1])
            {
                builder.MoveTo(contour[0]);
                for (int j = 1; j < contour.Count - 1; j++)
                {
                    builder.LineTo(contour[j]);
                }

                builder.Close();
            }
        }
        return builder.Build();

        void AddEdges(List<Edge> edges)
        {
            foreach (Edge edge in edges)
            {
                edge.Cuts.Sort(static (left, right) => left.T.CompareTo(right.T));
                for (int i = 1; i < edge.Cuts.Count; i++)
                {
                    Cut cut0 = edge.Cuts[i - 1], cut1 = edge.Cuts[i];
                    if ((cut1.T - cut0.T) * Vector2.Distance(edge.A, edge.B) <= epsilon * .1f)
                    {
                        continue;
                    }

                    Vector2 p = Canonicalize(cut0.Position);
                    Vector2 q = Canonicalize(cut1.Position);
                    if (p == q)
                    {
                        continue;
                    }

                    Vector2 direction = Vector2.Normalize(q - p), normal = new(-direction.Y, direction.X);
                    Vector2 middle = (p + q) * .5f;
                    float coordinateUlp = MathF.Max(MathF.Abs(MathF.BitIncrement(middle.X) - middle.X), MathF.Abs(MathF.BitIncrement(middle.Y) - middle.Y));
                    float offset = MathF.Min(Vector2.Distance(p, q) * .1f,
                        MathF.Max(MathF.Max(epsilon * 2, tolerance * .001f), coordinateUlp * 4));
                    bool left = Evaluate(middle + normal * offset), right = Evaluate(middle - normal * offset);
                    if (left == right)
                    {
                        continue;
                    }

                    (Vector2 A, Vector2 B) segment = left ? (p, q) : (q, p);
                    SegmentKey key = SegmentKey.Create(segment.A, segment.B);
                    if (seen.Add(key))
                    {
                        segments.Add(segment);
                    }
                }
            }
        }

        bool Evaluate(Vector2 point)
        {
            bool insideFirst = IsInside(firstSet, point);
            bool insideSecond = IsInside(secondSet, point);
            return operation switch
            {
                DrawingBooleanOp.Union => insideFirst || insideSecond,
                DrawingBooleanOp.Intersection => insideFirst && insideSecond,
                DrawingBooleanOp.Difference => insideFirst && !insideSecond,
                _ => insideFirst ^ insideSecond
            };
        }

        Vector2 Canonicalize(Vector2 point)
        {
            long cellX = (long)Math.Floor(point.X / (double)epsilon), cellY = (long)Math.Floor(point.Y / (double)epsilon);
            for (long x = cellX - 1; x <= cellX + 1; x++)
            {
                for (long y = cellY - 1; y <= cellY + 1; y++)
                {
                    if (vertexCells.TryGetValue((x, y), out List<Vector2>? candidates))
                    {
                        foreach (Vector2 candidate in candidates)
                        {
                            if (Vector2.DistanceSquared(point, candidate) <= epsilon * epsilon)
                            {
                                return candidate;
                            }
                        }
                    }
                }
            }

            Vector2 canonical = Snap(point, epsilon);
            if (!vertexCells.TryGetValue((cellX, cellY), out List<Vector2>? bucket))
            {
                vertexCells.Add((cellX, cellY), bucket = []);
            }

            bucket.Add(canonical);
            return canonical;
        }
    }

    private static FlattenedPath Flatten(DrawingPath path, float tolerance)
    {
        List<List<Vector2>> rings = [];
        List<Edge> edges = [];
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, tolerance))
        {
            List<Vector2> points = contour.Span.ToArray().ToList();
            if (points.Count > 1 && points[0] == points[^1])
            {
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count < 3)
            {
                continue;
            }

            rings.Add(points);
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Count];
                if (a != b)
                {
                    edges.Add(new Edge(a, b));
                }
            }
        }
        return new FlattenedPath(path.FillRule, rings, edges);
    }

    private static bool IsInside(FlattenedPath path, Vector2 point)
    {
        int winding = 0;
        foreach (List<Vector2> ring in path.Rings)
        {
            for (int i = 0; i < ring.Count; i++)
            {
                Vector2 a = ring[i], b = ring[(i + 1) % ring.Count];
                if (a.Y <= point.Y)
                {
                    if (b.Y > point.Y && Cross(a, b, point) > 0)
                    {
                        winding++;
                    }
                }
                else if (b.Y <= point.Y && Cross(a, b, point) < 0)
                {
                    winding--;
                }
            }
        }

        return path.FillRule == DrawingFillRule.EvenOdd ? (Math.Abs(winding) & 1) != 0 : winding != 0;
    }

    private static bool TryIntersection(Edge a, Edge b, float epsilon)
    {
        double rx = a.B.X - a.A.X, ry = a.B.Y - a.A.Y, sx = b.B.X - b.A.X, sy = b.B.Y - b.A.Y;
        double cross = rx * sy - ry * sx;
        double qx = b.A.X - a.A.X, qy = b.A.Y - a.A.Y;
        if (Math.Abs(cross) <= epsilon * Math.Max(Math.Sqrt(rx * rx + ry * ry), Math.Sqrt(sx * sx + sy * sy)))
        {
            return false;
        }

        double ta = (qx * sy - qy * sx) / cross, tb = (qx * ry - qy * rx) / cross;
        double taEpsilon = epsilon / Math.Max(epsilon, Math.Sqrt(rx * rx + ry * ry));
        double tbEpsilon = epsilon / Math.Max(epsilon, Math.Sqrt(sx * sx + sy * sy));
        if (ta < -taEpsilon || ta > 1 + taEpsilon || tb < -tbEpsilon || tb > 1 + tbEpsilon)
        {
            return false;
        }

        ta = Math.Clamp(ta, 0, 1);
        tb = Math.Clamp(tb, 0, 1);
        Vector2 point = new((float)(a.A.X + rx * ta), (float)(a.A.Y + ry * ta));
        if (ta <= taEpsilon)
        {
            point = a.A;
        }
        else if (ta >= 1 - taEpsilon)
        {
            point = a.B;
        }
        else if (tb <= tbEpsilon)
        {
            point = b.A;
        }
        else if (tb >= 1 - tbEpsilon)
        {
            point = b.B;
        }

        a.Cuts.Add(new((float)ta, point));
        b.Cuts.Add(new((float)tb, point));
        return true;
    }

    private static void AddCollinearCuts(Edge a, Edge b, float epsilon)
    {
        Vector2 da = a.B - a.A, db = b.B - b.A;
        double cross = (double)da.X * db.Y - (double)da.Y * db.X;
        Vector2 offset = b.A - a.A;
        double lineCross = (double)offset.X * da.Y - (double)offset.Y * da.X;
        if (Math.Abs(cross) > epsilon * Math.Max(da.Length(), db.Length()) ||
            Math.Abs(lineCross) > epsilon * Math.Max(epsilon, da.Length()))
        {
            return;
        }

        float aa = da.LengthSquared(), bb = db.LengthSquared();
        if (aa <= 1e-12f || bb <= 1e-12f)
        {
            return;
        }

        AddCut(a, Vector2.Dot(b.A - a.A, da) / aa, b.A, epsilon / MathF.Sqrt(aa));
        AddCut(a, Vector2.Dot(b.B - a.A, da) / aa, b.B, epsilon / MathF.Sqrt(aa));
        AddCut(b, Vector2.Dot(a.A - b.A, db) / bb, a.A, epsilon / MathF.Sqrt(bb));
        AddCut(b, Vector2.Dot(a.B - b.A, db) / bb, a.B, epsilon / MathF.Sqrt(bb));
    }

    private static void AddCut(Edge edge, float value, Vector2 point, float epsilon)
    {
        if (value >= -epsilon && value <= 1 + epsilon)
        {
            edge.Cuts.Add(new(Math.Clamp(value, 0, 1), point));
        }
    }
    private static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    private static Vector2 Snap(Vector2 point, float epsilon) => new(MathF.Round(point.X / epsilon) * epsilon, MathF.Round(point.Y / epsilon) * epsilon);

    private sealed class FlattenedPath(DrawingFillRule fillRule, List<List<Vector2>> rings, List<Edge> edges)
    {
        public DrawingFillRule FillRule { get; } = fillRule;
        public List<List<Vector2>> Rings { get; } = rings;
        public List<Edge> Edges { get; } = edges;
    }

    private readonly record struct Cut(float T, Vector2 Position);

    private sealed class Edge
    {
        public Edge(Vector2 a, Vector2 b)
        {
            A = a;
            B = b;
            Cuts = [new(0, a), new(1, b)];
        }
        public Vector2 A { get; }
        public Vector2 B { get; }
        public List<Cut> Cuts { get; }
    }

    private readonly record struct SegmentKey(Vector2 First, Vector2 Second)
    {
        public static SegmentKey Create(Vector2 a, Vector2 b) =>
            a.X < b.X || (a.X == b.X && a.Y <= b.Y) ? new(a, b) : new(b, a);
    }
}
