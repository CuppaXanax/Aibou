// Surface nets and gradient correction adapted from Anime Pilot models/form.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Modeling;

/// <summary>Builds signed fields and extracts indexed meshes.</summary>
public static class Solids
{
    /// <summary>Smooth minimum over the given blend radius.</summary>
    public static double Melt(double a, double b, double radius)
    {
        if (radius <= 0)
        {
            return Math.Min(a, b);
        }
        double h = Math.Max(0, radius - Math.Abs(a - b));
        return Math.Min(a, b) - .25 * h * h / radius;
    }

    /// <summary>Combines two fields with an optional rounded transition.</summary>
    public static Field Union(Field a, Field b, double blend = 0) =>
        (x, y, z) => Melt(a(x, y, z), b(x, y, z), blend);

    /// <summary>Approximate signed distance to an axis-aligned ellipsoid.</summary>
    public static Field Ellipsoid(Vector3 center, Vector3 radii)
    {
        if (!(radii.X > 0 && radii.Y > 0 && radii.Z > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(radii));
        }
        return (x, y, z) =>
        {
            double a = (x - center.X) / radii.X;
            double b = (y - center.Y) / radii.Y;
            double c = (z - center.Z) / radii.Z;
            double d = Math.Sqrt(a * a + b * b + c * c);
            if (d < 1e-10)
            {
                return -Math.Min(radii.X, Math.Min(radii.Y, radii.Z));
            }
            a /= radii.X;
            b /= radii.Y;
            c /= radii.Z;
            return d * (d - 1) / Math.Sqrt(a * a + b * b + c * c);
        };
    }

    /// <summary>Use a box with at least one empty cell around the solid. Output ordering is independent of worker count.</summary>
    public static AibouMesh Carve(Field field, Vector3 min, Vector3 max, double cell, int workers = 2)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(workers);
        if (!(cell > 0 && double.IsFinite(cell) && min.X < max.X && min.Y < max.Y && min.Z < max.Z))
        {
            throw new ArgumentException("Expected ordered bounds and a finite positive cell size.");
        }
        int Size(float extent) => checked(1 + (int)Math.Ceiling(extent / cell));
        int nx = Size(max.X - min.X);
        int ny = Size(max.Y - min.Y);
        int nz = Size(max.Z - min.Z);
        int slab = checked(nx * ny);
        double[] d = new double[checked(slab * nz)];
        int[] ids = new int[d.Length];
        Array.Fill(ids, -1);
        int[] corner = [0, 1, nx, nx + 1, slab, slab + 1, slab + nx, slab + nx + 1];
        ParallelOptions options = new() { MaxDegreeOfParallelism = workers };
        Parallel.For(0, nz, options, k =>
        {
            for (int j = 0; j < ny; j++)
            {
                for (int i = 0; i < nx; i++)
                {
                    d[k * slab + j * nx + i] = field(min.X + i * cell, min.Y + j * cell, min.Z + k * cell);
                }
            }
        });
        List<(int Cell, AibouVertex Vertex)>[] slices = new List<(int, AibouVertex)>[nz - 1];
        Parallel.For(0, nz - 1, options, k =>
        {
            List<(int, AibouVertex)> slice = [];
            slices[k] = slice;
            for (int j = 0; j < ny - 1; j++)
            {
                for (int i = 0; i < nx - 1; i++)
                {
                    int c = k * slab + j * nx + i;
                    int mask = 0;
                    for (int a = 0; a < 8; a++)
                    {
                        if (d[c + corner[a]] < 0)
                        {
                            mask |= 1 << a;
                        }
                    }
                    if (mask is 0 or 255)
                    {
                        continue;
                    }
                    Vector3 sum = default;
                    int hits = 0;
                    for (int a = 0; a < 8; a++)
                    {
                        for (int axis = 1; axis <= 4; axis *= 2)
                        {
                            int b = a | axis;
                            if (((mask >> a ^ mask >> b) & 1) == 0)
                            {
                                continue;
                            }
                            double da = d[c + corner[a]];
                            double db = d[c + corner[b]];
                            sum += Vector3.Lerp(Corner(a), Corner(b), (float)(da / (da - db)));
                            hits++;
                        }
                    }
                    Vector3 p = min + (new Vector3(i, j, k) + sum / hits) * (float)cell;
                    slice.Add((c, Project(field, p, cell)));
                }
            }
        });
        List<AibouVertex> vertices = [];
        List<uint> indices = [];
        foreach (var slice in slices)
        {
            foreach ((int c, AibouVertex vertex) in slice)
            {
                ids[c] = vertices.Count;
                vertices.Add(vertex);
                if (c < slab || c % slab < nx || c % nx == 0)
                {
                    continue;
                }
                Quad(c, 1, nx, slab);
                Quad(c, nx, slab, 1);
                Quad(c, slab, 1, nx);
            }
        }
        return Forms.Mesh("Solid", [.. vertices], [.. indices]);

        static Vector3 Corner(int a) => new(a & 1, (a >> 1) & 1, (a >> 2) & 1);

        void Quad(int c, int axis, int u, int v)
        {
            bool inside = d[c] < 0;
            if (inside == (d[c + axis] < 0))
            {
                return;
            }
            if (!inside)
            {
                (u, v) = (v, u);
            }
            uint a = (uint)ids[c - u - v];
            uint b = (uint)ids[c - v];
            uint p = (uint)ids[c];
            uint e = (uint)ids[c - u];
            indices.AddRange([a, b, p, a, p, e]);
        }
    }

    private static AibouVertex Project(Field f, Vector3 p, double cell)
    {
        double e = cell * .2;
        Vector3 normal = default;
        for (int step = 0; step <= 3; step++)
        {
            double x = p.X;
            double y = p.Y;
            double z = p.Z;
            Vector3 gradient = new(
                (float)((f(x + e, y, z) - f(x - e, y, z)) / (2 * e)),
                (float)((f(x, y + e, z) - f(x, y - e, z)) / (2 * e)),
                (float)((f(x, y, z + e) - f(x, y, z - e)) / (2 * e)));
            normal = Forms.Unit(gradient, Vector3.UnitY);
            if (step < 3)
            {
                p -= normal * (float)Math.Clamp(f(x, y, z) / Math.Max(.5, gradient.Length()), -cell, cell);
            }
        }
        return new() { Position = p, Normal = normal };
    }
}
