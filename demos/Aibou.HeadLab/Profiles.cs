using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using static System.Numerics.Vector3;

namespace HeadLab;

readonly record struct Vertex(Vector3 P, Vector3 N, Vector2 UV, float Error = 0, Vector3 ArmWeight = default);
readonly record struct Triangle(Vertex A, Vertex B, Vertex C);

static class Profiles
{
    // Reconnect UV splits for contour tracing, retaining the original per-corner UVs for rendering.
    static (int, int, int) Key(Vector3 p) =>
        ((int)MathF.Round(p.X * 100000), (int)MathF.Round(p.Y * 100000), (int)MathF.Round(p.Z * 100000));

    public static IEnumerable<Triangle[]> Parts(AibouMesh mesh, AibouSkeleton? skeleton)
    {
        var joints = skeleton?.Joints ?? [];
        Vector3 ArmChain(int index)
        {
            Vector3 influence = default;
            for (int j = index; j >= 0; j = joints[j].ParentIndex)
            {
                string name = joints[j].Name;
                if (name.Contains("_hand01_hand_", StringComparison.Ordinal))
                {
                    return Vector3.One;
                }
                if (name.Contains("_arm01_forearm", StringComparison.Ordinal))
                {
                    influence.Y = 1;
                }
                if (name.Contains("_arm01_", StringComparison.Ordinal))
                {
                    influence.X = 1;
                }
            }
            return influence;
        }
        var arm = Enumerable.Range(0, joints.Length).Select(ArmChain).ToArray();
        Vector3 Weight(uint joint, float weight) => joint < arm.Length ? arm[joint] * weight : default;
        var points = new Dictionary<(int, int, int), int>();
        var parent = Enumerable.Range(0, mesh.Vertices.Length).ToArray();
        int Root(int i)
        {
            while (parent[i] != i)
            {
                i = parent[i];
            }
            return i;
        }
        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            var key = Key(mesh.Vertices[i].Position);
            if (!points.TryAdd(key, i))
            {
                parent[i] = points[key];
            }
        }
        var lod = mesh.Lods[0];
        var indices = mesh.Indices.AsSpan((int)lod.IndexOffset, (int)lod.IndexCount).ToArray();
        int Index(int i) => (int)indices[i];
        Vertex Read(int i)
        {
            var v = mesh.Vertices[Index(i)];
            var w = v.BoneWeights;
            Vector3 influence = Weight(v.BoneIndex0, w.X) + Weight(v.BoneIndex1, w.Y)
                + Weight(v.BoneIndex2, w.Z) + Weight(v.BoneIndex3, w.W);
            return new Vertex(v.Position, v.Normal, v.TexCoord, ArmWeight: influence);
        }
        for (int i = 0; i < indices.Length; i += 3)
        {
            int r = Root(Index(i));
            parent[Root(Index(i + 1))] = r;
            parent[Root(Index(i + 2))] = r;
        }
        foreach (var group in Enumerable.Range(0, indices.Length / 3).GroupBy(i => Root(Index(3 * i))))
        {
            var part = group.Select(i => new Triangle(Read(3 * i), Read(3 * i + 1), Read(3 * i + 2))).ToArray();
            // The retracted eyelids are entirely inside the eyes in the supplied rest pose.
            if (part.Max(t => t.A.P.X) - part.Min(t => t.A.P.X) > .01f)
            {
                yield return part;
            }
        }
    }

    // Each cut forms a single closed polygon. Follow crossed edges, not polar angle:
    // a concave socket can intersect the same radial line more than once.
    static Vector3[] Section(Triangle[] source, float x, int samples)
    {
        var points = new List<Vector3>();
        var edges = new Dictionary<((int, int, int), (int, int, int)), int>();
        var links = new Dictionary<int, int>();
        int Cut(Vector3 a, Vector3 b)
        {
            if (a.X > b.X)
            {
                (a, b) = (b, a);
            }
            var key = (Key(a), Key(b));
            if (edges.TryAdd(key, points.Count))
            {
                points.Add(Lerp(a, b, (x - a.X) / (b.X - a.X)));
            }
            return edges[key];
        }
        foreach (var t in source)
        {
            var (a, b, c) = (t.A.P, t.B.P, t.C.P);
            bool left = a.X < x, mid = b.X < x, right = c.X < x;
            if (left == mid && mid == right)
            {
                continue;
            }
            if (left == mid)
            {
                (a, b, c) = (c, a, b);
            }
            else if (left == right)
            {
                (a, b, c) = (b, c, a);
            }
            int u = Cut(a, b), v = Cut(a, c);
            links.Add(a.X < x ? u : v, a.X < x ? v : u);
        }
        var path = new Vector3[points.Count + 1];
        var arc = new float[path.Length];
        int node = 0;
        for (int i = 0; i < path.Length; i++)
        {
            path[i] = points[node];
            if (i > 0)
            {
                arc[i] = arc[i - 1] + Distance(path[i - 1], path[i]);
                if (node == 0 && i < points.Count)
                {
                    throw new InvalidDataException($"Multiple contours at X={x}.");
                }
            }
            node = links[node];
        }
        var ring = new Vector3[samples];
        int j = 1;
        for (int i = 0; i < samples; i++)
        {
            float d = arc[^1] * i / samples;
            while (arc[j] <= d)
            {
                j++;
            }
            ring[i] = Lerp(path[j - 1], path[j], (d - arc[j - 1]) / (arc[j] - arc[j - 1]));
        }
        return ring;
    }

    // The recessed pupil folds back on itself. Revolve each measured profile segment
    // separately so its UVs never cross the seam between the iris and sclera.
    public static Triangle[] Eye(Triangle[] source, int sectors)
    {
        var points = source.SelectMany(t => new[] { t.A.P, t.B.P, t.C.P }).ToArray();
        Vector3 center = (points.Aggregate(Min) + points.Aggregate(Max)) * .5f;
        float Plane(float z) => MathF.Round(z, 5);
        var rings = points.GroupBy(p => Plane(p.Z)).ToDictionary(g => g.Key, g =>
            (Z: g.Average(p => p.Z), Radius: g.Average(p => Distance(p, new Vector3(center.X, center.Y, p.Z)))));
        var result = new List<Triangle>();
        foreach (var band in source.GroupBy(t =>
            (Lo: Plane(MathF.Min(t.A.P.Z, MathF.Min(t.B.P.Z, t.C.P.Z))),
             Hi: Plane(MathF.Max(t.A.P.Z, MathF.Max(t.B.P.Z, t.C.P.Z))))))
        {
            var surface = new Surface(band.ToArray());
            var lo = rings[band.Key.Lo];
            var hi = rings[band.Key.Hi];
            Vertex At((float Z, float Radius) ring, int i)
            {
                var (s, c) = MathF.SinCos(MathF.Tau * (i % sectors) / sectors);
                float r = ring.Radius < .00001f ? 0 : ring.Radius;
                Vector3 p = new(center.X + c * r, center.Y + s * r, ring.Z);
                return surface.Nearest(p) with { P = p };
            }
            for (int i = 0; i < sectors; i++)
            {
                if (lo.Radius > .00001f)
                {
                    result.Add(new(At(lo, i), At(lo, i + 1), At(hi, i)));
                }
                if (hi.Radius > .00001f)
                {
                    result.Add(new(At(hi, i), At(lo, i + 1), At(hi, i + 1)));
                }
            }
        }
        return result.ToArray();
    }

    public static Triangle[] Loft(Triangle[] source, int sections, int samples)
    {
        var vertices = source.SelectMany(t => new[] { t.A.P, t.B.P, t.C.P }).ToArray();
        Vector3 low = vertices.MinBy(p => p.X), high = vertices.MaxBy(p => p.X);
        var cage = new Vector3[sections + 1][];
        cage[0] = Enumerable.Repeat(low, samples).ToArray();
        cage[sections] = Enumerable.Repeat(high, samples).ToArray();
        for (int i = 1; i < sections; i++)
        {
            float t = .5f - .5f * MathF.Cos(i * MathF.PI / sections);
            var ring = Section(source, float.Lerp(low.X, high.X, t), samples);
            // Phase-match neighbouring loops before interpolating to avoid twisting the surface.
            int shift = Enumerable.Range(0, samples).MinBy(k =>
            {
                float sum = 0;
                for (int j = 0; j < samples; j++)
                {
                    sum += DistanceSquared(ring[(j + k) % samples], cage[i - 1][j]);
                }
                return sum;
            });
            cage[i] = [.. ring.Skip(shift), .. ring.Take(shift)];
        }
        int rows = 2 * sections, cols = 2 * samples;
        var grid = new Vector3[rows + 1, cols];
        for (int i = 0; i <= rows; i++)
        {
            for (int j = 0; j < cols; j++)
            {
                Vector3 Along(int row)
                {
                    var ring = cage[Math.Clamp(row, 0, sections)];
                    int k = j / 2;
                    return SplineMath.CatmullRom(ring[(k + samples - 1) % samples], ring[k],
                        ring[(k + 1) % samples], ring[(k + 2) % samples], j % 2 * .5f);
                }
                int r = i / 2;
                grid[i, j] = SplineMath.CatmullRom(Along(r - 1), Along(r), Along(r + 1), Along(r + 2), i % 2 * .5f);
            }
        }
        var surface = new Surface(source);
        var fit = new Vertex[rows + 1, cols];
        for (int i = 0; i <= rows; i++)
        {
            for (int j = 0; j < cols; j++)
            {
                Vector3 p = grid[i, j];
                var nearest = surface.Nearest(p);
                Vector3 n = Cross(grid[Math.Min(rows, i + 2), j] - grid[Math.Max(0, i - 2), j],
                    grid[i, (j + 2) % cols] - grid[i, (j + cols - 2) % cols]);
                n = n.LengthSquared() < 1e-18f ? nearest.N : Normalize(n);
                fit[i, j] = nearest with { P = p, N = Dot(n, nearest.N) < 0 ? -n : n };
            }
        }
        var result = new List<Triangle>();
        for (int i = 0; i < rows; i++)
        {
            for (int j = 0; j < cols; j++)
            {
                int k = (j + 1) % cols;
                if (i != 0)
                {
                    result.Add(new(fit[i, j], fit[i + 1, j], fit[i, k]));
                }
                if (i != rows - 1)
                {
                    result.Add(new(fit[i, k], fit[i + 1, j], fit[i + 1, k]));
                }
            }
        }
        return result.ToArray();
    }
}
