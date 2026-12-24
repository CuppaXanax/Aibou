using System.Numerics;
using static System.Numerics.Vector3;

namespace HeadLab;

static class BranchSurface
{
    // Rasterize all intersections along Z, then fill alternating intervals. The half-open
    // edge rule counts a crossing on a shared triangle edge exactly once.
    static bool[,,] Sample(Triangle[] source, Vector3 origin, float step, int nx, int ny, int nz)
    {
        var inside = new bool[nx, ny, nz];
        static double Edge(Vector3 a, Vector3 b, int x, int y) =>
            ((double)b.X - a.X) * (y - (double)a.Y) - ((double)b.Y - a.Y) * (x - (double)a.X);
        static bool Covers(double d, Vector3 a, Vector3 b) =>
            d > 0 || (d == 0 && (a.Y < b.Y || (a.Y == b.Y && a.X < b.X)));

        foreach (ref readonly var t in source.AsSpan())
        {
            Vector3 a = (t.A.P - origin) / step, b = (t.B.P - origin) / step, c = (t.C.P - origin) / step;
            if (Cross(b - a, c - a).Z < 0)
            {
                (b, c) = (c, b);
            }
            Vector3 lo = Min(a, Min(b, c)), hi = Max(a, Max(b, c));
            for (int x = (int)MathF.Ceiling(lo.X); x <= hi.X; x++)
            {
                for (int y = (int)MathF.Ceiling(lo.Y); y <= hi.Y; y++)
                {
                    double u = Edge(b, c, x, y), v = Edge(c, a, x, y), w = Edge(a, b, x, y);
                    if (Covers(u, b, c) && Covers(v, c, a) && Covers(w, a, b))
                    {
                        int z = (int)Math.Ceiling((a.Z * u + b.Z * v + c.Z * w) / (u + v + w));
                        inside[x, y, z] ^= true;
                    }
                }
            }
        }
        for (int x = 0; x < nx; x++)
        {
            for (int y = 0; y < ny; y++)
            {
                for (int z = 1; z < nz; z++)
                {
                    inside[x, y, z] ^= inside[x, y, z - 1];
                }
                if (inside[x, y, nz - 1])
                {
                    throw new InvalidDataException($"Open section at {x}, {y}.");
                }
            }
        }
        return inside;
    }

    // One net vertex cannot represent two sheets in a cell. At diagonal contacts,
    // remove the less-supported corner, preferring a gap over a fused pair of digits.
    static void Separate(bool[,,] mask)
    {
        int nx = mask.GetLength(0), ny = mask.GetLength(1), nz = mask.GetLength(2);
        int Support(int x, int y, int z) =>
            (mask[x - 1, y, z] ? 1 : 0) + (mask[x + 1, y, z] ? 1 : 0) +
            (mask[x, y - 1, z] ? 1 : 0) + (mask[x, y + 1, z] ? 1 : 0) +
            (mask[x, y, z - 1] ? 1 : 0) + (mask[x, y, z + 1] ? 1 : 0);
        bool changed;
        do
        {
            changed = false;
            for (int x = 1; x < nx - 1; x++)
            {
                for (int y = 1; y < ny - 1; y++)
                {
                    for (int z = 1; z < nz - 1; z++)
                    {
                        if (!mask[x, y, z])
                        {
                            continue;
                        }
                        for (int i = 0; i < 8 && mask[x, y, z]; i++)
                        {
                            int u = x + ((i & 1) == 0 ? -1 : 1);
                            int v = y + ((i & 2) == 0 ? -1 : 1);
                            int w = z + ((i & 4) == 0 ? -1 : 1);
                            if (mask[u, y, z] || mask[x, v, z] || mask[x, y, w])
                            {
                                continue;
                            }
                            if (mask[u, v, z])
                            {
                                w = z;
                            }
                            else if (mask[u, y, w])
                            {
                                v = y;
                            }
                            else if (mask[x, v, w])
                            {
                                u = x;
                            }
                            else if (!mask[u, v, w])
                            {
                                continue;
                            }
                            if (Support(x, y, z) <= Support(u, v, w))
                            {
                                mask[x, y, z] = false;
                            }
                            else
                            {
                                mask[u, v, w] = false;
                            }
                            changed = true;
                        }
                    }
                }
            }
        } while (changed);
    }

    // Surface nets: each crossing contributes to four neighbouring cells, then connects
    // their fitted points. Neither the source edges nor its triangle indices are reused.
    public static Triangle[] Rebuild(Triangle[] source, float step)
    {
        Vector3 lo = new(float.PositiveInfinity), hi = new(float.NegativeInfinity);
        foreach (ref readonly var t in source.AsSpan())
        {
            lo = Min(lo, Min(t.A.P, Min(t.B.P, t.C.P)));
            hi = Max(hi, Max(t.A.P, Max(t.B.P, t.C.P)));
        }
        Vector3 origin = lo - step * new Vector3(2.37f, 2.51f, 2.63f);
        Vector3 size = (hi - origin) / step + new Vector3(4);
        int nx = (int)size.X, ny = (int)size.Y, nz = (int)size.Z;
        var inside = Sample(source, origin, step, nx, ny, nz);
        Separate(inside);
        var cells = new int[nx * ny * nz];
        var sums = new List<Vector4>();
        var faces = new List<(int A, int B, int C, int D)>();
        int Cell(int index, Vector3 mid)
        {
            if (cells[index] == 0)
            {
                sums.Add(default);
                cells[index] = sums.Count;
            }
            int id = cells[index] - 1;
            sums[id] += new Vector4(mid, 1);
            return id;
        }
        void Face(int index, int u, int v, Vector3 mid, bool outward)
        {
            int a = Cell(index, mid), b = Cell(index - u, mid);
            int c = Cell(index - u - v, mid), d = Cell(index - v, mid);
            faces.Add(outward ? (a, b, c, d) : (a, d, c, b));
        }
        for (int x = 1; x < nx - 1; x++)
        {
            for (int y = 1; y < ny - 1; y++)
            {
                for (int z = 1; z < nz - 1; z++)
                {
                    bool here = inside[x, y, z];
                    int index = (x * ny + y) * nz + z;
                    if (here != inside[x + 1, y, z])
                    {
                        Face(index, nz, 1, new Vector3(x + .5f, y, z), here);
                    }
                    if (here != inside[x, y + 1, z])
                    {
                        Face(index, 1, ny * nz, new Vector3(x, y + .5f, z), here);
                    }
                    if (here != inside[x, y, z + 1])
                    {
                        Face(index, ny * nz, nz, new Vector3(x, y, z + .5f), here);
                    }
                }
            }
        }

        // For a closed quad net E = 2F, so Euler's V - E + F reduces to V - F.
        if (sums.Count - faces.Count != 2 || !Closed(faces, sums.Count))
        {
            throw new InvalidDataException("Grid resolution introduced a pinch, handle or disconnected shell.");
        }
        Console.WriteLine($"Closed net: step {step:F6}, {sums.Count} cells, {faces.Count} quads");
        var surface = new Surface(source);
        var vertices = new Vertex[sums.Count];
        for (int i = 0; i < sums.Count; i++)
        {
            var s = sums[i];
            Vector3 seed = origin + new Vector3(s.X, s.Y, s.Z) * (step / s.W);
            var nearest = surface.Nearest(seed);
            // Retain some of the cell centre to avoid collapsing adjacent samples onto a crease.
            Vector3 p = Lerp(seed, nearest.P, .94f);
            vertices[i] = nearest with { P = p, Error = Distance(p, nearest.P) };
        }
        var result = new Triangle[2 * faces.Count];
        int next = 0;
        foreach (var (a, b, c, d) in faces)
        {
            result[next++] = new(vertices[a], vertices[b], vertices[c]);
            result[next++] = new(vertices[c], vertices[d], vertices[a]);
        }
        return result;
    }

    // The supplied body and tail are each a single closed genus-zero shell.
    // Every directed edge must have exactly one reverse, with no disconnected islands.
    static bool Closed(List<(int A, int B, int C, int D)> faces, int count)
    {
        var edges = new HashSet<(int, int)>();
        var parent = Enumerable.Range(0, count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }
        foreach (var (a, b, c, d) in faces)
        {
            if (!edges.Add((a, b)) || !edges.Add((b, c)) || !edges.Add((c, d)) || !edges.Add((d, a)))
            {
                return false;
            }
            int root = Root(a);
            parent[Root(b)] = parent[Root(c)] = parent[Root(d)] = root;
        }
        return edges.All(e => edges.Contains((e.Item2, e.Item1))) && parent.All(i => Root(i) == Root(0));
    }
}
