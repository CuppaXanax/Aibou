using System.Numerics;
using static System.Numerics.Vector3;

namespace HeadLab;

// Per-part queries prevent an ear or pupil from picking up the head's texture at a contact.
sealed class Surface
{
    readonly Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
    readonly Surface? left, right;
    readonly Triangle[]? leaf;

    public Surface(Triangle[] triangles)
    {
        foreach (ref readonly var t in triangles.AsSpan())
        {
            min = Min(min, Min(t.A.P, Min(t.B.P, t.C.P)));
            max = Max(max, Max(t.A.P, Max(t.B.P, t.C.P)));
        }
        if (triangles.Length <= 12)
        {
            leaf = triangles;
            return;
        }
        Vector3 size = max - min;
        int axis = size.X > size.Y ? 0 : 1;
        if (size.Z > size[axis])
        {
            axis = 2;
        }
        static Vector3 Sum(in Triangle t) => t.A.P + t.B.P + t.C.P;
        Array.Sort(triangles, (a, b) => Sum(a)[axis].CompareTo(Sum(b)[axis]));
        int mid = triangles.Length / 2;
        left = new(triangles[..mid]);
        right = new(triangles[mid..]);
    }

    public Vertex Nearest(Vector3 p)
    {
        Vertex hit = new(default, default, default, float.PositiveInfinity);
        Search(p, ref hit);
        return hit with { Error = MathF.Sqrt(hit.Error) };
    }

    float Bound(Vector3 p) => DistanceSquared(p, Clamp(p, min, max));

    void Search(Vector3 p, ref Vertex hit)
    {
        if (leaf == null)
        {
            var a = left!;
            var b = right!;
            if (a.Bound(p) > b.Bound(p))
            {
                (a, b) = (b, a);
            }
            if (a.Bound(p) < hit.Error)
            {
                a.Search(p, ref hit);
            }
            if (b.Bound(p) < hit.Error)
            {
                b.Search(p, ref hit);
            }
            return;
        }
        foreach (ref readonly var t in leaf.AsSpan())
        {
            Vector3 w = Weights(p, t.A.P, t.B.P, t.C.P);
            Vector3 q = t.A.P * w.X + t.B.P * w.Y + t.C.P * w.Z;
            float d = DistanceSquared(p, q);
            if (d < hit.Error)
            {
                hit = new(q, Normalize(t.A.N * w.X + t.B.N * w.Y + t.C.N * w.Z),
                    t.A.UV * w.X + t.B.UV * w.Y + t.C.UV * w.Z, d,
                    t.A.ArmWeight * w.X + t.B.ArmWeight * w.Y + t.C.ArmWeight * w.Z);
            }
        }
    }

    // Barycentrics of the closest point, including all three edge and vertex regions.
    static Vector3 Weights(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a;
        float d1 = Dot(ab, p - a), d2 = Dot(ac, p - a);
        if (d1 <= 0 && d2 <= 0)
        {
            return UnitX;
        }
        float d3 = Dot(ab, p - b), d4 = Dot(ac, p - b);
        if (d3 >= 0 && d4 <= d3)
        {
            return UnitY;
        }
        float z = d1 * d4 - d3 * d2;
        if (z <= 0 && d1 >= 0 && d3 <= 0)
        {
            return Lerp(UnitX, UnitY, d1 / (d1 - d3));
        }
        float d5 = Dot(ab, p - c), d6 = Dot(ac, p - c);
        if (d6 >= 0 && d5 <= d6)
        {
            return UnitZ;
        }
        float y = d5 * d2 - d1 * d6;
        if (y <= 0 && d2 >= 0 && d6 <= 0)
        {
            return Lerp(UnitX, UnitZ, d2 / (d2 - d6));
        }
        float x = d3 * d6 - d5 * d4;
        if (x <= 0 && d4 >= d3 && d5 >= d6)
        {
            return Lerp(UnitY, UnitZ, (d4 - d3) / (d4 - d3 + d5 - d6));
        }
        return new Vector3(x, y, z) / (x + y + z);
    }
}
