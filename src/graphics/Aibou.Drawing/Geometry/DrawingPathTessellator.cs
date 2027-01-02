using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Builds triangle meshes for fills and strokes.</summary>
public static class DrawingPathTessellator
{
#pragma warning disable AIBOU012 // Each thread reuses its own scratch indices, never a host or a drawing resource.
    [ThreadStatic]
    private static List<int>? _earRing;
#pragma warning restore AIBOU012

    /// <summary>Tessellates flattened contours into triangles.</summary>
    public static DrawingMesh2D TessellateFill(DrawingPath path, float tolerance = 0.25f)
    {
        ArgumentNullException.ThrowIfNull(path);
        List<Vector2> vertices = [];
        List<int> indices = [];
        List<List<Vector2>> rings = [];
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, tolerance))
        {
            List<Vector2> ring = contour.Span.ToArray().ToList();
            if (ring.Count > 1 && ring[0] == ring[^1])
            {
                ring.RemoveAt(ring.Count - 1);
            }

            if (ring.Count >= 3 && MathF.Abs(SignedArea(ring)) > 1e-6f)
            {
                rings.Add(ring);
            }
        }
        int[] parents = Enumerable.Repeat(-1, rings.Count).ToArray();
        int[] depths = new int[rings.Count];
        for (int i = 0; i < rings.Count; i++)
        {
            float parentArea = float.PositiveInfinity;
            for (int j = 0; j < rings.Count; j++)
            {
                if (i == j || MathF.Abs(SignedArea(rings[j])) <= MathF.Abs(SignedArea(rings[i])))
                {
                    continue;
                }

                if (!RingStrictlyContains(rings[j], rings[i]))
                {
                    continue;
                }

                float area = MathF.Abs(SignedArea(rings[j]));
                if (area < parentArea)
                {
                    parents[i] = j;
                    parentArea = area;
                }
            }
            int current = parents[i];
            while (current >= 0)
            {
                depths[i]++;
                current = parents[current];
            }
        }
        bool[] holes = new bool[rings.Count];
        bool[] outerBoundaries = new bool[rings.Count];
        int[] winding = new int[rings.Count];
        bool[] windingComputed = new bool[rings.Count];
        for (int i = 0; i < rings.Count; i++)
        {
            ComputeWinding(i);
            int parentWinding = parents[i] < 0 ? 0 : winding[parents[i]];
            holes[i] = path.FillRule == DrawingFillRule.EvenOdd
                ? (depths[i] & 1) != 0
                : winding[i] == 0 && parentWinding != 0;
            outerBoundaries[i] = path.FillRule == DrawingFillRule.NonZero
                ? winding[i] != 0 && parentWinding == 0
                : (depths[i] & 1) == 0;
        }
        for (int i = 0; i < rings.Count; i++)
        {
            if (!outerBoundaries[i])
            {
                continue;
            }

            List<Vector2> merged = SignedArea(rings[i]) < 0 ? rings[i].AsEnumerable().Reverse().ToList() : new List<Vector2>(rings[i]);
            List<int> containedHoles = [];
            for (int h = 0; h < rings.Count; h++)
            {
                if (!holes[h])
                {
                    continue;
                }

                int parent = parents[h];
                while (parent >= 0 && holes[parent])
                {
                    parent = parents[parent];
                }

                if (parent == i)
                {
                    containedHoles.Add(h);
                }
            }
            containedHoles.Sort((left, right) => MaxX(rings[right]).CompareTo(MaxX(rings[left])));
            for (int h = 0; h < containedHoles.Count; h++)
            {
                merged = BridgeHole(merged, rings[containedHoles[h]], containedHoles.Skip(h + 1).Select(index => rings[index]).ToList());
            }

            AddPolygon(merged, vertices, indices);
        }
        return new DrawingMesh2D(vertices.ToArray(), indices.ToArray());

        int ComputeWinding(int index)
        {
            if (windingComputed[index])
            {
                return winding[index];
            }

            int parentWinding = parents[index] < 0 ? 0 : ComputeWinding(parents[index]);
            winding[index] = path.FillRule == DrawingFillRule.NonZero
                ? parentWinding + Math.Sign(SignedArea(rings[index]))
                : ((depths[index] & 1) == 0 ? Math.Sign(SignedArea(rings[index])) : 0);
            windingComputed[index] = true;
            return winding[index];
        }
    }

    /// <summary>Writes fill mesh data into caller-provided reusable buffers.</summary>
    public static void TessellateFill(DrawingPath path, List<Vector2> vertices, List<int> indices, float tolerance = 0.25f)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(indices);
        ArgumentNullException.ThrowIfNull(path);
        if (TryTessellateSingleContour(path, vertices, indices))
        {
            return;
        }

        DrawingMesh2D mesh = TessellateFill(path, tolerance);
        int offset = vertices.Count;
        vertices.AddRange(mesh.Vertices);
        foreach (int index in mesh.Indices)
        {
            indices.Add(offset + index);
        }
    }

    private static bool TryTessellateSingleContour(DrawingPath path, List<Vector2> vertices, List<int> indices)
    {
        int moveCount = 0, pointCount = 0;
        foreach (DrawingPathVerb verb in path.Verbs.Span)
        {
            if (verb == DrawingPathVerb.MoveTo)
            {
                moveCount++;
            }
            else if (verb == DrawingPathVerb.LineTo)
            {
                pointCount++;
            }
            else if (verb != DrawingPathVerb.Close)
            {
                return false;
            }
        }
        if (moveCount != 1 || pointCount < 2)
        {
            return false;
        }

        ReadOnlySpan<Vector2> points = path.Points.Span;
        // Explicit LineTo(start) is equivalent to implicit closure for fills. A duplicate
        // vertex otherwise lies on both adjacent ears and prevents either being clipped.
        while (points.Length > 1 && points[^1] == points[0])
        {
            points = points[..^1];
        }
        if (points.Length < 3)
        {
            return false;
        }

        int baseIndex = vertices.Count;
        for (int i = 0; i < points.Length; i++)
        {
            vertices.Add(points[i]);
        }

        List<int> ring = _earRing ??= new List<int>(points.Length);
        ring.Clear();
        float area = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 a = points[i], b = points[(i + 1) % points.Length];
            area += a.X * b.Y - b.X * a.Y;
        }
        if (area > 0)
        {
            for (int i = 0; i < points.Length; i++)
            {
                ring.Add(i);
            }
        }
        else
        {
            for (int i = points.Length - 1; i >= 0; i--)
            {
                ring.Add(i);
            }
        }

        int guard = points.Length * points.Length;
        while (ring.Count > 2 && guard-- > 0)
        {
            bool cut = false;
            for (int i = 0; i < ring.Count; i++)
            {
                int a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                Vector2 pa = points[a], pb = points[b], pc = points[c];
                if (Cross(pa, pb, pc) <= 1e-6f)
                {
                    continue;
                }

                bool contains = false;
                for (int j = 0; j < ring.Count; j++)
                {
                    int q = ring[j];
                    if (q == a || q == b || q == c)
                    {
                        continue;
                    }

                    if (InTriangle(points[q], pa, pb, pc))
                    {
                        contains = true;
                        break;
                    }
                }
                if (contains)
                {
                    continue;
                }

                indices.Add(baseIndex + a);
                indices.Add(baseIndex + b);
                indices.Add(baseIndex + c);
                ring.RemoveAt(i);
                cut = true;
                break;
            }
            if (!cut)
            {
                break;
            }
        }
        return true;
    }

    /// <summary>Tessellates a path stroke, applying width, caps, joins, and dash pattern.</summary>
    public static DrawingMesh2D TessellateStroke(DrawingPath path, in DrawingStrokeStyle style, float tolerance = 0.25f)
    {
        DrawingStrokeStyle stroke = style;
        List<Vector2> v = [];
        List<int> ix = [];
        float half = MathF.Max(0, stroke.Width / 2);
        foreach (DrawingContour contour in DrawingPathFlattener.Flatten(path, tolerance))
        {
            List<Vector2> points = contour.Span.ToArray().ToList();
            if (points.Count < 2)
            {
                continue;
            }

            bool closed = contour.IsClosed && points[0] == points[^1];
            if (closed)
            {
                points.RemoveAt(points.Count - 1);
            }

            if (points.Count < 2)
            {
                continue;
            }

            float phase = stroke.DashOffset;
            int dashIndex = 0;
            bool on = true;
            ReadOnlySpan<float> dashes = stroke.DashPattern.Span;
            int dashCount = dashes.Length == 0 ? 0 : dashes.Length % 2 == 0 ? dashes.Length : dashes.Length * 2;
            if (dashes.Length > 0)
            {
                float period = 0;
                for (int i = 0; i < dashes.Length; i++)
                {
                    period += MathF.Max(0, dashes[i]);
                }

                if (dashes.Length % 2 != 0)
                {
                    period *= 2;
                }

                if (period <= 0)
                {
                    dashes = default;
                    dashCount = 0;
                }
                else
                {
                    phase = period > 0 ? ((phase % period) + period) % period : 0;
                    for (int guard = 0; guard < dashCount * 2 && dashes[dashIndex % dashes.Length] <= 0; guard++)
                    {
                        dashIndex = (dashIndex + 1) % dashCount;
                        on = !on;
                    }
                    while (dashes[dashIndex % dashes.Length] > 0 && phase >= dashes[dashIndex % dashes.Length])
                    {
                        phase -= dashes[dashIndex % dashes.Length];
                        dashIndex = (dashIndex + 1) % dashCount;
                        on = !on;
                        for (int guard = 0; guard < dashCount && dashes[dashIndex % dashes.Length] <= 0; guard++)
                        {
                            dashIndex = (dashIndex + 1) % dashCount;
                            on = !on;
                        }
                    }
                }
            }
            bool runCapStart = !closed || phase <= 1e-6f;
            if (dashes.Length == 0)
            {
                int segmentCount = closed ? points.Count : points.Count - 1;
                for (int i = 0; i < segmentCount; i++)
                {
                    Vector2 a = points[i], b = points[(i + 1) % points.Count], delta = b - a;
                    if (delta.LengthSquared() <= 1e-12f)
                    {
                        continue;
                    }

                    Vector2 tangent = Vector2.Normalize(delta);
                    bool capStart = !closed && i == 0, capEnd = !closed && i == segmentCount - 1;
                    AddSegment(a, b, tangent, capStart, capEnd);
                }
                int joinStart = closed ? 0 : 1, joinEnd = closed ? points.Count : points.Count - 1;
                for (int i = joinStart; i < joinEnd; i++)
                {
                    AddJoin(points[i % points.Count], points[i % points.Count] - points[(i - 1 + points.Count) % points.Count], points[(i + 1) % points.Count] - points[i % points.Count]);
                }

                if (stroke.LineCap == DrawingLineCap.Round && !closed)
                {
                    AddDisc(points[0]);
                    AddDisc(points[^1]);
                }
                continue;
            }

            List<Vector2> run = [];
            float dashLeft = MathF.Max(0, dashes[dashIndex % dashes.Length] - phase);
            int dashedSegmentCount = closed ? points.Count : points.Count - 1;
            for (int i = 0; i < dashedSegmentCount; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Count], delta = b - a;
                float length = delta.Length();
                if (length <= 1e-6f)
                {
                    continue;
                }

                Vector2 tangent = delta / length;
                float position = 0;
                while (position < length - 1e-6f)
                {
                    if (dashLeft <= 1e-6f)
                    {
                        if (on)
                        {
                            EmitRun(run, runCapStart, true);
                        }

                        dashIndex = (dashIndex + 1) % dashCount;
                        on = !on;
                        int emptyGuard = 0;
                        while (dashes[dashIndex % dashes.Length] <= 1e-6f && emptyGuard++ < dashCount)
                        {
                            dashIndex = (dashIndex + 1) % dashCount;
                            on = !on;
                        }
                        dashLeft = dashes[dashIndex % dashes.Length];
                        if (on)
                        {
                            runCapStart = true;
                            run.Add(a + tangent * position);
                        }
                        continue;
                    }
                    float step = MathF.Min(dashLeft, length - position);
                    Vector2 from = a + tangent * position, to = a + tangent * (position + step);
                    if (on)
                    {
                        if (run.Count == 0)
                        {
                            run.Add(from);
                        }

                        run.Add(to);
                    }
                    position += step;
                    dashLeft -= step;
                    if (dashLeft <= 1e-6f && on)
                    {
                        EmitRun(run, runCapStart, true);
                    }
                }
                if (on && run.Count > 0 && run[^1] != b)
                {
                    run.Add(b);
                }
            }
            if (run.Count > 1)
            {
                EmitRun(run, runCapStart, !closed);
            }
        }
        return new DrawingMesh2D(v.ToArray(), ix.ToArray());

        void EmitRun(List<Vector2> runPoints, bool capStart, bool capEnd)
        {
            if (runPoints.Count < 2)
            {
                runPoints.Clear();
                return;
            }
            for (int j = 1; j < runPoints.Count; j++)
            {
                Vector2 delta = runPoints[j] - runPoints[j - 1];
                if (delta.LengthSquared() <= 1e-12f)
                {
                    continue;
                }

                AddSegment(runPoints[j - 1], runPoints[j], Vector2.Normalize(delta), capStart && j == 1, capEnd && j == runPoints.Count - 1);
                if (j > 1)
                {
                    AddJoin(runPoints[j - 1], runPoints[j - 1] - runPoints[j - 2], delta);
                }
            }
            if (stroke.LineCap == DrawingLineCap.Round)
            {
                if (capStart)
                {
                    AddDisc(runPoints[0]);
                }

                if (capEnd)
                {
                    AddDisc(runPoints[^1]);
                }
            }
            runPoints.Clear();
        }

        void AddSegment(Vector2 a, Vector2 b, Vector2 tangent, bool capStart, bool capEnd)
        {
            if (stroke.LineCap == DrawingLineCap.Square)
            {
                if (capStart)
                {
                    a -= tangent * half;
                }

                if (capEnd)
                {
                    b += tangent * half;
                }
            }
            Vector2 n = new(-tangent.Y * half, tangent.X * half);
            int o = v.Count;
            v.Add(a + n);
            v.Add(a - n);
            v.Add(b + n);
            v.Add(b - n);
            ix.Add(o);
            ix.Add(o + 1);
            ix.Add(o + 2);
            ix.Add(o + 2);
            ix.Add(o + 1);
            ix.Add(o + 3);
        }
        void AddDisc(Vector2 center)
        {
            int o = v.Count;
            v.Add(center);
            int count = 12;
            for (int j = 0; j < count; j++)
            {
                float angle = MathF.Tau * j / count;
                v.Add(center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * half);
            }
            for (int j = 0; j < count; j++)
            {
                ix.Add(o);
                ix.Add(o + 1 + j);
                ix.Add(o + 1 + (j + 1) % count);
            }
        }
        void AddJoin(Vector2 center, Vector2 incoming, Vector2 outgoing)
        {
            if (incoming.LengthSquared() <= 1e-8f || outgoing.LengthSquared() <= 1e-8f)
            {
                return;
            }

            incoming = Vector2.Normalize(incoming);
            outgoing = Vector2.Normalize(outgoing);
            float cross = incoming.X * outgoing.Y - incoming.Y * outgoing.X;
            if (MathF.Abs(cross) <= 1e-5f)
            {
                return;
            }

            if (stroke.LineJoin == DrawingLineJoin.Round)
            {
                AddDisc(center);
                return;
            }
            float side = cross > 0 ? -1 : 1;
            Vector2 n1 = new(-incoming.Y * half * side, incoming.X * half * side);
            Vector2 n2 = new(-outgoing.Y * half * side, outgoing.X * half * side);
            Vector2 p1 = center + n1, p2 = center + n2;
            // The miter tip extends the bevel; both joins need the wedge between the segments.
            int o = v.Count;
            v.Add(center);
            v.Add(p1);
            v.Add(p2);
            ix.Add(o);
            ix.Add(o + 1);
            ix.Add(o + 2);
            if (stroke.LineJoin == DrawingLineJoin.Miter)
            {
                float t = ((p2.X - p1.X) * outgoing.Y - (p2.Y - p1.Y) * outgoing.X) / cross;
                Vector2 miter = p1 + incoming * t;
                if (Vector2.Distance(center, miter) <= MathF.Max(1, stroke.MiterLimit) * half)
                {
                    ix.Add(o + 1);
                    ix.Add(o + 3);
                    ix.Add(o + 2);
                    v.Add(miter);
                }
            }
        }
    }

    private static float SignedArea(List<Vector2> p)
    {
        float area = 0;
        for (int i = 0; i < p.Count; i++)
        {
            Vector2 a = p[i], b = p[(i + 1) % p.Count];
            area += a.X * b.Y - b.X * a.Y;
        }
        return area * .5f;
    }
    private static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    private static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c) => Cross(a, b, p) >= -1e-6f && Cross(b, c, p) >= -1e-6f && Cross(c, a, p) >= -1e-6f;
    private static bool RingStrictlyContains(List<Vector2> outer, List<Vector2> inner)
    {
        for (int i = 0; i < inner.Count; i++)
        {
            if (!PointInRing(outer, inner[i]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool PointInRing(List<Vector2> ring, Vector2 point)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            if ((ring[i].Y > point.Y) != (ring[j].Y > point.Y) && point.X < (ring[j].X - ring[i].X) * (point.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private static float MaxX(List<Vector2> ring)
    {
        float max = float.NegativeInfinity;
        foreach (Vector2 point in ring)
        {
            max = MathF.Max(max, point.X);
        }

        return max;
    }

    private static List<Vector2> BridgeHole(List<Vector2> outer, List<Vector2> hole, List<List<Vector2>> remainingHoles)
    {
        List<Vector2> inner = SignedArea(hole) > 0 ? hole.AsEnumerable().Reverse().ToList() : new List<Vector2>(hole);
        int hi = 0;
        for (int i = 1; i < inner.Count; i++)
        {
            if (inner[i].X > inner[hi].X || (inner[i].X == inner[hi].X && inner[i].Y < inner[hi].Y))
            {
                hi = i;
            }
        }

        Vector2 h = inner[hi];
        int oi = -1;
        float best = float.PositiveInfinity;
        for (int i = 0; i < outer.Count; i++)
        {
            Vector2 candidate = outer[i];
            float distance = Vector2.DistanceSquared(h, candidate);
            if (distance >= best || !Visible(h, candidate, outer, inner, remainingHoles, i, hi))
            {
                continue;
            }

            oi = i;
            best = distance;
        }
        if (oi < 0)
        {
            float nearestX = float.PositiveInfinity;
            int hitEdge = -1;
            Vector2 rayHit = default;
            for (int i = 0; i < outer.Count; i++)
            {
                Vector2 a = outer[i], b = outer[(i + 1) % outer.Count];
                if ((a.Y > h.Y) == (b.Y > h.Y))
                {
                    continue;
                }

                float x = a.X + (h.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y);
                Vector2 candidate = new(x, h.Y);
                if (x <= h.X || x >= nearestX || !Visible(h, candidate, outer, inner, remainingHoles, i, hi))
                {
                    continue;
                }

                nearestX = x;
                rayHit = candidate;
                hitEdge = i;
            }
            if (hitEdge < 0)
            {
                return outer;
            }

            outer.Insert(hitEdge + 1, rayHit);
            return BridgeHole(outer, inner, remainingHoles);
        }
        List<Vector2> result = new(outer.Count + inner.Count + 2);
        for (int i = 0; i <= oi; i++)
        {
            result.Add(outer[i]);
        }

        result.Add(h);
        for (int i = 1; i <= inner.Count; i++)
        {
            result.Add(inner[(hi + i) % inner.Count]);
        }

        result.Add(outer[oi]);
        for (int i = oi + 1; i < outer.Count; i++)
        {
            result.Add(outer[i]);
        }

        return result;
    }

    private static bool Visible(Vector2 a, Vector2 b, List<Vector2> outer, List<Vector2> hole, List<List<Vector2>> remainingHoles, int outerIndex, int holeIndex)
    {
        for (int i = 0; i < outer.Count; i++)
        {
            Vector2 c = outer[i], d = outer[(i + 1) % outer.Count];
            if (i == outerIndex || (i + 1) % outer.Count == outerIndex)
            {
                continue;
            }

            if (SegmentsCross(a, b, c, d))
            {
                return false;
            }
        }
        for (int i = 0; i < hole.Count; i++)
        {
            Vector2 c = hole[i], d = hole[(i + 1) % hole.Count];
            if (i == holeIndex || (i + 1) % hole.Count == holeIndex)
            {
                continue;
            }

            if (SegmentsCross(a, b, c, d))
            {
                return false;
            }
        }
        foreach (List<Vector2> otherHole in remainingHoles)
        {
            for (int i = 0; i < otherHole.Count; i++)
            {
                if (SegmentsCross(a, b, otherHole[i], otherHole[(i + 1) % otherHole.Count]))
                {
                    return false;
                }
            }
        }

        Vector2 midpoint = (a + b) * .5f;
        if (!PointInRing(outer, midpoint) || PointInRing(hole, midpoint))
        {
            return false;
        }

        foreach (List<Vector2> otherHole in remainingHoles)
        {
            if (PointInRing(otherHole, midpoint))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float ab1 = Cross(a, b, c), ab2 = Cross(a, b, d), cd1 = Cross(c, d, a), cd2 = Cross(c, d, b);
        return ab1 * ab2 < -1e-6f && cd1 * cd2 < -1e-6f;
    }

    private static void AddPolygon(List<Vector2> polygon, List<Vector2> vertices, List<int> indices)
    {
        int baseIndex = vertices.Count;
        vertices.AddRange(polygon);
        List<int> ring = Enumerable.Range(0, polygon.Count).ToList();
        int guard = polygon.Count * polygon.Count * 2;
        while (ring.Count > 2 && guard-- > 0)
        {
            bool cut = false;
            for (int i = 0; i < ring.Count; i++)
            {
                int a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                if (Cross(polygon[a], polygon[b], polygon[c]) <= 1e-6f)
                {
                    continue;
                }

                bool contains = false;
                foreach (int q in ring)
                {
                    if (q == a || q == b || q == c || polygon[q] == polygon[a] || polygon[q] == polygon[b] || polygon[q] == polygon[c])
                    {
                        continue;
                    }

                    if (InTriangle(polygon[q], polygon[a], polygon[b], polygon[c]))
                    {
                        contains = true;
                        break;
                    }
                }
                if (contains)
                {
                    continue;
                }

                indices.Add(baseIndex + a);
                indices.Add(baseIndex + b);
                indices.Add(baseIndex + c);
                ring.RemoveAt(i);
                cut = true;
                break;
            }
            if (!cut)
            {
                break;
            }
        }
    }
}
