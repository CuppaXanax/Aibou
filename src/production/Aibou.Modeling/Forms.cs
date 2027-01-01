// Adapted from Anime Pilot models/form.ts and kit.ts (MIT; see THIRD-PARTY-NOTICES.md).
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Modeling;

/// <summary>Indexed mesh construction. Inputs are borrowed; output arrays belong to the caller.</summary>
public static class Forms
{
    /// <summary>Cubic interpolation of the selected column against increasing row keys, clamped at both ends.</summary>
    public static double Table(double[][] rows, double x, int column = 1)
    {
        if (x <= rows[0][0])
        {
            return rows[0][column];
        }
        if (x >= rows[^1][0])
        {
            return rows[^1][column];
        }
        int i = 0;
        while (x > rows[i + 1][0])
        {
            i++;
        }
        double Slope(int k)
        {
            double[] a = rows[Math.Max(0, k - 1)];
            double[] b = rows[Math.Min(rows.Length - 1, k + 1)];
            return (b[column] - a[column]) / (b[0] - a[0]);
        }
        double h = rows[i + 1][0] - rows[i][0];
        double t = (x - rows[i][0]) / h;
        double u = 1 - t;
        return rows[i][column] * u * u * (1 + 2 * t) + rows[i + 1][column] * t * t * (1 + 2 * u)
            + h * t * u * (u * Slope(i) - t * Slope(i + 1));
    }

    /// <summary>Clamped Catmull-Rom interpolation with equally spaced control parameters.</summary>
    public static Vector3 Curve(ReadOnlySpan<Vector3> points, double t)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(points.Length, 2);
        double step = Math.Clamp(t, 0, 1) * (points.Length - 1);
        int i = Math.Min((int)step, points.Length - 2);
        float u = (float)(step - i);
        Vector3 a = points[Math.Max(0, i - 1)];
        Vector3 b = points[i];
        Vector3 c = points[i + 1];
        Vector3 d = points[Math.Min(i + 2, points.Length - 1)];
        return b + .5f * u * (c - a + u * (2 * a - 5 * b + 4 * c - d + u * (3 * (b - c) + d - a)));
    }

    /// <summary>Normalizes a vector, using the supplied fallback at singularities.</summary>
    public static Vector3 Unit(Vector3 v, Vector3 fallback) =>
        v.LengthSquared() > 1e-22f ? Vector3.Normalize(v) : fallback;

    /// <summary>Takes ownership of the supplied streams, fills missing tangents and computes bounds.</summary>
    public static AibouMesh Mesh(string name, AibouVertex[] vertices, uint[] indices)
    {
        BoundingBox bounds = BoundingBox.Empty;
        foreach (ref AibouVertex vertex in vertices.AsSpan())
        {
            bounds.Min = Vector3.Min(bounds.Min, vertex.Position);
            bounds.Max = Vector3.Max(bounds.Max, vertex.Position);
            if (vertex.Tangent == default)
            {
                Vector3 axis = Math.Abs(vertex.Normal.Y) > .95f ? Vector3.UnitZ : Vector3.UnitY;
                vertex.Tangent = new(Unit(Vector3.Cross(axis, vertex.Normal), Vector3.UnitX), 1);
            }
        }
        return new()
        {
            Name = name, Vertices = vertices, Indices = indices, Bounds = bounds,
            Lods = [new() { IndexCount = (uint)indices.Length }]
        };
    }

    /// <summary>Concatenates generated streams with rebased indices, preserving matching LOD ranges and meshlets.</summary>
    public static AibouMesh Join(string name, params ReadOnlySpan<AibouMesh> parts)
    {
        List<AibouVertex> vertices = [];
        List<uint> indices = [];
        int count = parts.Length == 0 ? 1 : Math.Max(1, parts[0].Lods.Length);
        foreach (AibouMesh part in parts)
        {
            if (Math.Max(1, part.Lods.Length) != count)
            {
                throw new ArgumentException("Generate matching levels for every part.", nameof(parts));
            }
            vertices.AddRange(part.Vertices);
        }
        MeshLod[] levels = new MeshLod[count];
        for (int i = 0; i < count; i++)
        {
            List<MeshletCluster> clusters = [];
            uint start = (uint)indices.Count;
            uint vertexBase = 0;
            float error = 0;
            foreach (AibouMesh part in parts)
            {
                var lod = part.Lods.Length == 0 ? new MeshLod { IndexCount = (uint)part.Indices.Length } : part.Lods[i];
                foreach (var cluster in lod.Meshlets)
                {
                    var moved = cluster;
                    moved.TriangleOffset = cluster.TriangleOffset - lod.IndexOffset + (uint)indices.Count;
                    clusters.Add(moved);
                }
                foreach (uint index in part.Indices.AsSpan((int)lod.IndexOffset, (int)lod.IndexCount))
                {
                    indices.Add(vertexBase + index);
                }
                vertexBase += (uint)part.Vertices.Length;
                error = Math.Max(error, lod.MaxScreenSpaceError);
            }
            levels[i] = new() { LodIndex = i, IndexOffset = start, IndexCount = (uint)indices.Count - start,
                MaxScreenSpaceError = error, Meshlets = [.. clusters] };
        }
        var mesh = Mesh(name, [.. vertices], [.. indices]);
        return new() { Name = name, Vertices = mesh.Vertices, Indices = mesh.Indices, Bounds = mesh.Bounds, Lods = levels };
    }

    /// <summary>Upload each part through the caller's content manager and bind the returned handles.</summary>
    public static AibouModel Model(string name, ReadOnlySpan<AibouMesh> parts,
        Func<AibouMesh, ModelPrimitiveBinding> publish, AssetHandle<AibouSkeleton> skeleton = default)
    {
        BoundingBox bounds = BoundingBox.Empty;
        List<ModelPrimitiveBinding> bindings = [];
        foreach (AibouMesh part in parts)
        {
            bounds.Min = Vector3.Min(bounds.Min, part.Bounds.Min);
            bounds.Max = Vector3.Max(bounds.Max, part.Bounds.Max);
            bindings.Add(publish(part));
        }
        return new()
        {
            Name = name, Bounds = bounds, Skeleton = skeleton, Primitives = [.. bindings],
            Meshes = [.. bindings.Select(b => b.Mesh).Distinct()],
            Materials = [.. bindings.Select(b => b.Material).Distinct()]
        };
    }

    /// <summary>Samples the unit square. Wrap smooths normals across the duplicated horizontal seam.</summary>
    public static AibouMesh Grid(int columns, int rows, Sheet at, bool wrap = false, bool flip = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        int width = columns + 1;
        AibouVertex[] vertices = new AibouVertex[checked(width * (rows + 1))];
        List<uint> indices = new(checked(columns * rows * 6));
        for (int j = 0; j <= rows; j++)
        {
            for (int i = 0; i <= columns; i++)
            {
                double u = (double)i / columns;
                double v = (double)j / rows;
                int p = i + j * width;
                vertices[p] = new() { Position = at(u, v), TexCoord = new((float)u, (float)v) };
                if (i != 0 && j != 0)
                {
                    uint a = (uint)(p - width - 1);
                    uint b = a + 1;
                    uint c = (uint)p;
                    uint d = c - 1;
                    if (flip)
                    {
                        (b, d) = (d, b);
                    }
                    indices.AddRange([a, b, c, a, c, d]);
                }
            }
        }
        for (int p = 0; p < vertices.Length; p++)
        {
            int i = p % width;
            int j = p / width;
            int left = i > 0 ? p - 1 : p + (wrap ? columns - 1 : 0);
            int right = i < columns ? p + 1 : p - (wrap ? columns - 1 : 0);
            Vector3 du = vertices[right].Position - vertices[left].Position;
            Vector3 dv = vertices[j < rows ? p + width : p].Position - vertices[j > 0 ? p - width : p].Position;
            vertices[p].Normal = Unit(Vector3.Cross(du, dv) * (flip ? -1 : 1), Vector3.UnitY);
            vertices[p].Tangent = new(Unit(du, Vector3.UnitX), flip ? -1 : 1);
        }
        return Mesh("Sheet", vertices, [.. indices]);
    }

    /// <summary>Builds a rounded band between two measured edge splines, optionally fitted to another form.</summary>
    public static AibouMesh Ribbon(Vector3[] left, Vector3[] right, int across, int along,
        Func<Vector3, double, double, Vector3>? fit = null, bool flip = false)
    {
        return Grid(across, along, (u, v) =>
        {
            Vector3 p = Vector3.Lerp(Curve(left, v), Curve(right, v), (float)u);
            return fit?.Invoke(p, u, v) ?? p;
        }, flip: flip);
    }

    /// <summary>Transports a cross-section along a spline, with radius as a function of normalized length parameter.</summary>
    public static AibouMesh Tube(Vector3[] path, int steps, int sides, Func<double, double> radius,
        float flatten = 1, Vector3? facing = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);
        Vector3[] across = new Vector3[steps + 1];
        Vector3[] forward = new Vector3[steps + 1];
        Vector3 axis = facing ?? Vector3.UnitZ;
        for (int i = 0; i <= steps; i++)
        {
            double t = (double)i / steps;
            Vector3 dir = Unit(Curve(path, t + .001) - Curve(path, t - .001), Vector3.UnitY);
            Vector3 candidate = Vector3.Cross(axis, dir);
            if (candidate.LengthSquared() < 1e-8f)
            {
                candidate = Vector3.Cross(Math.Abs(dir.Y) < .9f ? Vector3.UnitY : Vector3.UnitX, dir);
            }
            across[i] = Vector3.Normalize(candidate);
            forward[i] = Vector3.Cross(dir, across[i]);
            axis = forward[i];
        }
        return Grid(sides, steps, (u, v) =>
        {
            int i = (int)Math.Round(v * steps);
            float angle = (float)(Math.Tau * u);
            return Curve(path, v) + (float)radius(v) * (across[i] * MathF.Cos(angle) + forward[i] * (flatten * MathF.Sin(angle)));
        }, wrap: true);
    }
}
