using System.Numerics;
using Aibou.Content.Assets;
using static Aibou.Modeling.Forms;

namespace Aibou.Modeling.HardSurface;

/// <summary>Counterclockwise XY profiles without a repeated endpoint. Distances are in model units.</summary>
public static class Tooling
{
    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    private static Vector2 Radial(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

    /// <summary>Centered rectangular stock.</summary>
    public static Vector2[] Rectangle(float width, float height) =>
        [new(-width / 2, -height / 2), new(width / 2, -height / 2), new(width / 2, height / 2), new(-width / 2, height / 2)];

    /// <summary>Regular polygon.</summary>
    public static Vector2[] Circle(float radius, int sides = 32)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sides, 3);
        return [.. Enumerable.Range(0, sides).Select(i => Radial(MathF.Tau * i / sides) * radius)];
    }

    /// <summary>Convex hull by monotone chain, excluding collinear interior points.</summary>
    public static Vector2[] Hull(IEnumerable<Vector2> points)
    {
        Vector2[] ordered = [.. points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y)];
        List<Vector2> chain = [];
        foreach (int direction in new[] { 1, -1 })
        {
            int start = chain.Count;
            for (int j = 0; j < ordered.Length; j++)
            {
                Vector2 p = ordered[direction == 1 ? j : ordered.Length - 1 - j];
                while (chain.Count >= start + 2 && Cross(chain[^1] - chain[^2], p - chain[^1]) <= 0)
                {
                    chain.RemoveAt(chain.Count - 1);
                }
                chain.Add(p);
            }
            if (chain.Count > start)
            {
                chain.RemoveAt(chain.Count - 1);
            }
        }
        if (chain.Count < 3)
        {
            throw new ArgumentException("Expected three non-collinear points.", nameof(points));
        }
        return [.. chain];
    }

    /// <summary>Mitered parallel contour. Negative distances inset; stop before any edge collapses.</summary>
    public static Vector2[] Offset(Vector2[] profile, float distance)
    {
        Vector2[] result = new Vector2[profile.Length];
        for (int i = 0; i < profile.Length; i++)
        {
            Vector2 a = Vector2.Normalize(profile[i] - profile[(i + profile.Length - 1) % profile.Length]);
            Vector2 b = Vector2.Normalize(profile[(i + 1) % profile.Length] - profile[i]);
            float divisor = 1 + Vector2.Dot(a, b);
            if (!(divisor > 1e-6f))
            {
                throw new ArgumentException("Repeated or reversing profile edge.", nameof(profile));
            }
            result[i] = profile[i] + new Vector2(a.Y + b.Y, -a.X - b.X) * (distance / divisor);
        }
        return result;
    }

    /// <summary>Truncates convex corners at the tangent points of the specified radius.</summary>
    public static Vector2[] Chamfer(Vector2[] profile, float radius) => Fillet(profile, radius, 1);

    /// <summary>Replaces convex corners with tangent arcs. Radius must fit adjoining edges.</summary>
    public static Vector2[] Fillet(Vector2[] profile, float radius, int steps = 4)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(radius);
        Vector2[] centers = Offset(profile, -radius);
        List<Vector2> result = [];
        for (int i = 0; i < profile.Length; i++)
        {
            Vector2 a = profile[i] - profile[(i + profile.Length - 1) % profile.Length];
            Vector2 b = profile[(i + 1) % profile.Length] - profile[i];
            float turn = MathF.Atan2(Cross(a, b), Vector2.Dot(a, b));
            if (turn <= 0)
            {
                throw new ArgumentException("Expected strictly convex CCW profile.", nameof(profile));
            }
            float start = MathF.Atan2(-a.X, a.Y);
            for (int j = 0; j <= steps; j++)
            {
                result.Add(centers[i] + radius * Radial(start + turn * j / steps));
            }
        }
        return [.. result];
    }

    /// <summary>Closed straight prism along +Z, centered at zero.</summary>
    public static AibouMesh Extrude(Vector2[] profile, float depth) =>
        Loft([(profile, -depth / 2), (profile, depth / 2)]);

    /// <summary>Prism with inset edges at both ends. Use convex stock with sufficient clearance.</summary>
    public static AibouMesh Bevel(Vector2[] profile, float depth, float width)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(width, depth / 2);
        Vector2[] end = Offset(profile, -width);
        return Loft([(end, -depth / 2), (profile, -depth / 2 + width), (profile, depth / 2 - width), (end, depth / 2)]);
    }

    /// <summary>Closed loft of matching planar sections in increasing Z. Caps support simple concave profiles.</summary>
    public static AibouMesh Loft((Vector2[] Points, float Z)[] sections, bool smoothSides = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sections.Length, 2);
        int n = sections[0].Points.Length;
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 3);
        List<AibouMesh> parts = [];
        for (int i = 1; i < sections.Length; i++)
        {
            var a = sections[i - 1];
            var b = sections[i];
            if (b.Points.Length != n || b.Z <= a.Z)
            {
                throw new ArgumentException("Expected matching sections in increasing Z.", nameof(sections));
            }
            Vector3 At(int k, double v) => Vector3.Lerp(new(a.Points[k % n], a.Z), new(b.Points[k % n], b.Z), (float)v);
            if (smoothSides)
            {
                parts.Add(Grid(n, 1, (u, v) => At((int)Math.Round(u * n), v), wrap: true));
            }
            else
            {
                for (int k = 0; k < n; k++)
                {
                    parts.Add(Grid(1, 1, (u, v) => At(k + (int)u, v)));
                }
            }
        }
        parts.Add(Cap(sections[0].Points, sections[0].Z, -1));
        parts.Add(Cap(sections[^1].Points, sections[^1].Z, 1));
        return Join("Loft", [.. parts]);
    }

    private static AibouMesh Cap(Vector2[] p, float z, int sign)
    {
        List<int> ring = [.. Enumerable.Range(0, p.Length)];
        List<uint> indices = [];
        while (ring.Count > 2)
        {
            int i = 0;
            for (; i < ring.Count; i++)
            {
                int a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                if (Cross(p[b] - p[a], p[c] - p[a]) <= 0 || ring.Any(k => k != a && k != b && k != c
                    && Cross(p[b] - p[a], p[k] - p[a]) >= 0 && Cross(p[c] - p[b], p[k] - p[b]) >= 0
                    && Cross(p[a] - p[c], p[k] - p[c]) >= 0))
                {
                    continue;
                }
                indices.AddRange([(uint)a, (uint)b, (uint)c]);
                break;
            }
            if (i == ring.Count)
            {
                throw new ArgumentException("Expected a simple CCW polygon.", nameof(p));
            }
            ring.RemoveAt(i);
        }
        if (sign < 0)
        {
            indices.Reverse();
        }
        return Mesh("Cap", [.. p.Select(q => new AibouVertex { Position = new(q, z), Normal = sign * Vector3.UnitZ, TexCoord = q })], [.. indices]);
    }

    /// <summary>Box with optionally broken corners and end edges.</summary>
    public static AibouMesh Box(Vector3 size, float edge = 0)
    {
        var profile = Rectangle(size.X, size.Y);
        return edge == 0 ? Extrude(profile, size.Z) : Bevel(Chamfer(profile, edge), size.Z, edge);
    }

    /// <summary>Capped circular stock along Z.</summary>
    public static AibouMesh Cylinder(float radius, float depth, int sides = 32)
    {
        Vector2[] p = Circle(radius, sides);
        return Loft([(p, -depth / 2), (p, depth / 2)], smoothSides: true);
    }

    /// <summary>Lathe a bottom-to-top radius/height profile about Y. Hard breaks at profile rows.</summary>
    public static AibouMesh Revolve(Vector2[] profile, int sides = 32)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(profile.Length, 2);
        ArgumentOutOfRangeException.ThrowIfLessThan(sides, 3);
        List<AibouMesh> parts = [];
        for (int i = 1; i < profile.Length; i++)
        {
            Vector2 a = profile[i - 1], b = profile[i];
            if (a.X < 0 || b.X < 0 || a == b)
            {
                throw new ArgumentException("Expected distinct adjacent points and nonnegative radii.", nameof(profile));
            }
            if (a.X == 0 && b.X == 0)
            {
                continue;
            }
            Vector2 slope = Vector2.Normalize(b - a);
            AibouVertex[] vertices = new AibouVertex[2 * (sides + 1)];
            List<uint> indices = [];
            for (int k = 0; k <= sides; k++)
            {
                Vector2 axis = Radial(MathF.Tau * (k % sides) / sides);
                for (int end = 0; end < 2; end++)
                {
                    Vector2 p = end == 0 ? a : b;
                    vertices[2 * k + end] = new()
                    {
                        Position = new(p.X * axis.Y, p.Y, p.X * axis.X),
                        Normal = new(slope.Y * axis.Y, -slope.X, slope.Y * axis.X),
                        Tangent = new(axis.X, 0, -axis.Y, 1),
                        TexCoord = new((float)k / sides, end)
                    };
                }
                if (k < sides)
                {
                    uint j = (uint)(2 * k);
                    if (a.X > 0)
                    {
                        indices.AddRange([j, j + 2, j + 3]);
                    }
                    if (b.X > 0)
                    {
                        indices.AddRange([j, j + 3, j + 1]);
                    }
                }
            }
            parts.Add(Mesh("Lathe band", vertices, [.. indices]));
        }
        return Join("Revolution", [.. parts]);
    }

    /// <summary>Smooth ring about Z.</summary>
    public static AibouMesh Torus(float radius, float wire, int sides = 32, int segments = 10)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(wire);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(radius, wire);
        ArgumentOutOfRangeException.ThrowIfLessThan(sides, 3);
        ArgumentOutOfRangeException.ThrowIfLessThan(segments, 3);
        AibouMesh mesh = Grid(sides, segments, (u, v) =>
        {
            Vector2 axis = Radial((float)(u * Math.Tau));
            Vector2 section = Radial((float)(v * Math.Tau));
            return new(axis * (radius + section.X * wire), wire * section.Y);
        }, wrap: true);
        foreach (ref var vertex in mesh.Vertices.AsSpan())
        {
            Vector2 axis = Radial(vertex.TexCoord.X * MathF.Tau);
            vertex.Normal = Vector3.Normalize(vertex.Position - new Vector3(axis * radius, 0));
        }
        return mesh;
    }

    /// <summary>Open-ended sweep with a transported polygon section and sharp longitudinal edges.</summary>
    public static AibouMesh Sweep(Vector2[] profile, Vector3[] path, int steps, Vector3 up)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        Vector3[] x = new Vector3[steps + 1], y = new Vector3[steps + 1];
        for (int j = 0; j <= steps; j++)
        {
            double t = (double)j / steps;
            Vector3 axis = Unit(Curve(path, t + .001) - Curve(path, t - .001), Vector3.UnitZ);
            Vector3 side = Vector3.Cross(up, axis);
            if (side.LengthSquared() < 1e-10f)
            {
                throw new ArgumentException("Up must be transverse to the path.", nameof(up));
            }
            x[j] = Vector3.Normalize(side);
            up = y[j] = Vector3.Cross(axis, x[j]);
        }
        List<AibouMesh> strips = [];
        for (int i = 0; i < profile.Length; i++)
        {
            strips.Add(Grid(1, steps, (u, v) =>
            {
                int j = (int)Math.Round(v * steps);
                Vector2 q = profile[(i + (int)u) % profile.Length];
                return Curve(path, v) + x[j] * q.X + y[j] * q.Y;
            }));
        }
        return Join("Sweep", [.. strips]);
    }

    /// <summary>Reposition generated stock, preserving normal directions and winding under nonuniform scales and mirrors.</summary>
    public static AibouMesh Transform(AibouMesh source, Matrix4x4 matrix)
    {
        if (!Matrix4x4.Invert(matrix, out Matrix4x4 inverse))
        {
            throw new ArgumentException("Singular transform.", nameof(matrix));
        }
        var normal = Matrix4x4.Transpose(inverse);
        bool mirror = matrix.GetDeterminant() < 0;
        AibouVertex[] vertices = [.. source.Vertices];
        uint[] indices = [.. source.Indices];
        foreach (ref var v in vertices.AsSpan())
        {
            v.Position = Vector3.Transform(v.Position, matrix);
            v.Normal = Vector3.Normalize(Vector3.TransformNormal(v.Normal, normal));
            Vector3 tangent = Vector3.TransformNormal(new(v.Tangent.X, v.Tangent.Y, v.Tangent.Z), matrix);
            v.Tangent = new(Vector3.Normalize(tangent), mirror ? -v.Tangent.W : v.Tangent.W);
        }
        if (mirror)
        {
            Array.Reverse(indices);
        }
        return Mesh(source.Name, vertices, indices);
    }

    /// <summary>Negative-inside rounded box field.</summary>
    public static Field Block(Vector3 center, Vector3 half, double radius = 0) => (x, y, z) =>
    {
        double a = Math.Abs(x - center.X) - half.X + radius;
        double b = Math.Abs(y - center.Y) - half.Y + radius;
        double c = Math.Abs(z - center.Z) - half.Z + radius;
        static double Square(double x) => x > 0 ? x * x : 0;
        return Math.Sqrt(Square(a) + Square(b) + Square(c)) + Math.Min(0, Math.Max(a, Math.Max(b, c))) - radius;
    };

    /// <summary>Subtract a cutter field, optionally rounding the intersection.</summary>
    public static Field Cut(Field stock, Field cutter, double blend = 0) =>
        (x, y, z) => -Solids.Melt(-stock(x, y, z), cutter(x, y, z), blend);

    /// <summary>Keep only overlapping volume.</summary>
    public static Field Intersect(Field a, Field b, double blend = 0) =>
        (x, y, z) => -Solids.Melt(-a(x, y, z), -b(x, y, z), blend);

    /// <summary>Hollow stock inward.</summary>
    public static Field Shell(Field stock, double thickness) =>
        (x, y, z) => Math.Abs(stock(x, y, z) + thickness / 2) - thickness / 2;

    /// <summary>Independent operations in stable declaration order, using all available processors unless capped.</summary>
    public static AibouMesh[] Batch(Func<AibouMesh>[] jobs, int workers = -1)
    {
        AibouMesh[] result = new AibouMesh[jobs.Length];
        Parallel.For(0, jobs.Length, new ParallelOptions { MaxDegreeOfParallelism = workers }, i => result[i] = jobs[i]());
        return result;
    }
}
