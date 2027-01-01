// Adapted from Anime Pilot models/hair.ts and src/player/paint/hair.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Modeling;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;
using static Pilot.Head;

namespace Pilot;

internal static class Hair
{
    private static readonly Vector3 Mid = new(0, 1.565f, 0);
    private static readonly Vector3 Navy = new(.0385f, .049f, .118f);
    private static readonly Vector3 Ink = new(.005f, .006f, .016f);
    private static readonly double[][] Side = Polar(Locks.ToSide);
    private static readonly double[][] Front = Polar(Locks.ToFront);
    private static readonly double[][] Back = Polar(Locks.ToBack);
    private static readonly double[][] Setback = [[0, 0], [12, 11], [24, 22], [48, 28], [69, 37], [93, 36], [108, 30]];
    private static readonly double[][] Falloff = [[1.385, 0], [1.426, .1], [1.474, .36], [1.506, .58], [1.545, .9],
        [1.575, 1], [1.605, .96], [1.64, .55], [1.67, .12], [1.685, 0]];
    private static readonly double[][] Outward = [[0, 0], [8, 8], [25, 22], [45, 25], [62, 18], [80, 10]];

    private static double[][] Polar(double[][] rows) =>
        [.. rows.Select(q => new[] { Math.Atan2(q[1], q[0] - 1565) * 180 / Math.PI, double.Hypot(q[0] - 1565, q[1]) / 1000 })];

    private static float Reach(Vector3 direction)
    {
        float f = MathF.Acos(Math.Clamp(direction.Y, -1, 1)) * 180 / MathF.PI;
        double h = Math.Max(.00001, double.Hypot(direction.X, direction.Z));
        double s = Math.Abs(direction.X) / h;
        double c = Math.Abs(direction.Z) / h;
        float soft = direction.Z > 0 ? Smooth(28, 72, f) : 0;
        double e = direction.Z > 0 ? double.Lerp(2 + .1 * Smooth(5, 28, f), 1.5, soft) : 2 + .2 * Smooth(5, 35, f);
        static double Ease(double v, double k) => (double.Hypot(v, k) - k) / (double.Hypot(1, k) - k);
        double a = double.Lerp(s, Ease(s, .14), soft) / Table(Side, f);
        double b = double.Lerp(c, Ease(c, .1), soft) / Table(direction.Z > 0 ? Front : Back, f);
        float radius = (float)Math.Pow(Math.Pow(a, e) + Math.Pow(b, e), -1 / e) - .0012f;
        return float.Lerp(.134f, radius, Smooth(0, 6, f));
    }

    private static Vector3 Spot(double[] row)
    {
        Vector3 p = new((float)(row[0] * .000801), (float)(1.442 + (580 - row[1]) * .000801), 0);
        if (row.Length == 3)
        {
            p.Z = (float)row[2] / 1000;
            return p;
        }
        float low = 0;
        float high = .17f;
        for (int i = 0; i < 18; i++)
        {
            p.Z = (low + high) / 2;
            Vector3 delta = p - Mid;
            if (delta.Length() < Reach(Vector3.Normalize(delta)))
            {
                low = p.Z;
            }
            else
            {
                high = p.Z;
            }
        }
        return p;
    }

    private static AibouMesh Strand(AibouMesh mesh, int group, float line, float start = .15f)
    {
        foreach (ref AibouVertex vertex in mesh.Vertices.AsSpan())
        {
            Vector3 p = vertex.Position;
            float u = vertex.TexCoord.X;
            float v = vertex.TexCoord.Y;
            float edge = Math.Min(u, 1 - u);
            float strength = line * Smooth(start, start + .18f, v) * (1 - Smooth(0, .07f, edge));
            Vector3 color = Vector3.Lerp(Navy, Ink, strength);
            if (group == 1 && p.Y > 1.594f && p.Z > .025f)
            {
                float height = p.Y * 1000;
                float x = Math.Abs(p.X * 10);
                float a = .145f + .0676f * MathF.Sqrt(Math.Max(0, 1671 - height)) + .012f * Math.Max(0, height - 1671);
                float b = .192f + .025f * Smooth(1620, 1650, height) + .0591f * MathF.Sqrt(Math.Max(0, 1675 - height));
                float wedge = Smooth(a - .015f, a, x) * Smooth(b + .015f, b, x) * Smooth(1594, 1630, height);
                color = Vector3.Lerp(color, Ink, wedge * .53f);
            }
            float along = group switch { 1 => p.X * 10, 2 => u, _ => MathF.Atan2(p.X, -p.Z) };
            float distance = Locks.Highlight(group, along, p.Y * 1000);
            if (group == 3)
            {
                float shade = Smooth(.72f, .96f, v) * (1 - Smooth(.02f, .32f, edge));
                color = Vector3.Lerp(color, Ink, shade * .56f);
            }
            vertex.TexCoord = new(group * 10 + along, distance);
            vertex.TexCoord1 = new((float)AnimeKind.Hair, .63f);
            vertex.Color = new(color, group == 1 ? .62f : .8f);
            float widen = Smooth(1.43f, 1.53f, p.Y) * Smooth(1.67f, 1.56f, p.Y);
            vertex.Position *= new Vector3(1 + .023f * widen, 1, 1 + .015f * widen);
            if (p.Z < 0)
            {
                vertex.Position.Z -= .002f * widen * Smooth(0, -.045f, p.Z);
            }
            if (group == 4)
            {
                vertex.Color = new(Vector3.Lerp(new(.05f, .123f, .47f), color, Smooth(1.433f, 1.51f, p.Y)), .7f);
            }
        }
        return mesh;
    }

    public static AibouMesh Build(PartCache cache)
    {
        List<AibouMesh> parts = [];
        double[][] line = [[0, 38], [40, 46], [52, 70], [62, 90], [72, 106], [84, 106], [93, 98], [106, 100], [124, 124], [180, 134]];
        parts.Add(Strand(Grid(cache.Steps(100), cache.Steps(35), (u, v) =>
        {
            double a = (u * 2 - 1) * Math.PI;
            double f = Math.Max(.01, Table(line, Math.Abs(u * 2 - 1) * 180) * v) * Math.PI / 180;
            Vector3 d = new((float)(Math.Sin(f) * Math.Sin(a)), (float)Math.Cos(f), (float)(Math.Sin(f) * Math.Cos(a)));
            return Mid + d * (Reach(d) + .001f - .003f * Smooth(.4f, .95f, (float)f));
        }, wrap: true, flip: true), 0, 0));
        for (int i = 0; i < Locks.Left.Length - 1; i++)
        {
            Vector3[] left = [.. Locks.Right[i].Select(q => Vector3.Normalize(Spot(q) - Mid))];
            Vector3[] right = [.. Locks.Left[i + 1].Select(q => Vector3.Normalize(Spot(q) - Mid))];
            parts.Add(Strand(Ribbon(left, right, cache.Steps(18), cache.Steps(44), (point, u, v) =>
            {
                Vector3 d = Vector3.Normalize(point);
                float lift = (i % 2 == 0 ? -.0008f : .0008f) * Smooth(.62f, .77f, (float)v);
                float arch = .002f * MathF.Sin((float)u * MathF.PI) * Smooth(.25f, .68f, (float)v);
                Vector3 p = Mid + d * (Reach(d) + lift + arch);
                p.X += .0009f * ((float)u * 2 - 1) * (1 - Smooth(.59f, .74f, (float)v));
                return p;
            }, flip: true), 1, .95f, (float)Locks.Comb[i][0]));
        }
        foreach (int side in new[] { -1, 1 })
        {
            Vector3[] inner = [.. Locks.LockIn.Select(Spot)];
            Vector3[] outer = [.. Locks.LockOut.Select(Spot)];
            parts.Add(Strand(Ribbon(inner, outer, cache.Steps(24), cache.Steps(64), (p, u, v) =>
            {
                Vector3 d = Vector3.Normalize(p - Mid);
                float root = Smooth(1.547f, 1.589f, p.Y);
                p = Vector3.Lerp(p, Mid + d * (Reach(d) + .0035f * Smooth(1.699f, 1.667f, p.Y)), root);
                float bend = .005f * MathF.Sin((float)u * MathF.PI) * Smooth(1.683f, 1.57f, p.Y);
                p += new Vector3(bend, 0, bend + .004f * Smooth(1.694f, 1.658f, p.Y));
                p.X -= .0035f * Smooth(1.52f, 1.595f, p.Y);
                if (p.Y < 1.42f)
                {
                    double x = p.X / Table(Torso.Sections, p.Y);
                    double skin = Table(Torso.Sections, p.Y, 3) + Table(Torso.Sections, p.Y, 2) * Math.Sqrt(Math.Max(0, 1 - x * x));
                    p.Z = Math.Max(p.Z, (float)skin + .008f);
                }
                p.X *= side;
                return p;
            }, flip: side > 0), 2, .94f));
        }
        for (int i = 0; i < 9; i++)
        {
            Vector3 Curtain(double u, double v)
            {
                double taper = Smooth(.75f, 1, (float)v);
                double q = (i + double.Lerp(u, .5, taper) - 4.5) / 4.5;
                double h = double.Lerp(1600, 1030 + 16 * Math.Abs(i - 4), v);
                double a = Table(Locks.Drape, h, 4) * Math.PI / 180;
                double w = Table(Locks.Drape, h) * Table(Locks.Sleek, h);
                double edge = Table(Locks.Drape, h, 3);
                double back = Table(Locks.Drape, h, 2);
                double near = Smooth(1420, 1500, (float)h);
                double wide = double.Lerp(edge + (back - edge) * Math.Cos(a) / (Math.Cos(a) - 1),
                    Math.Min(Table(Locks.Widest, h), edge - 3), near);
                double angle = q * a;
                double z = Math.Abs(angle) > Math.PI / 2
                    ? wide + (edge - wide) * Math.Cos(angle) / Math.Cos(a)
                    : wide - (wide - back) * Math.Cos(angle);
                float blend = Smooth(1505, 1600, (float)h);
                Vector3 p = new Vector3((float)(w * Math.Sin(angle)), (float)h, (float)z) * .001f;
                p.X *= 1 - .09f * blend;
                p.Z *= 1 - .08f * blend;
                return p;
            }
            parts.Add(Strand(Grid(cache.Steps(16), cache.Steps(64), Curtain), 3, .65f));
            parts.Add(Strand(Grid(cache.Steps(16), cache.Steps(64), (u, v) =>
            {
                Vector3 p = Curtain(u, v);
                return new(p.X * .95f, p.Y, p.Z + .004f);
            }, flip: true), 4, .65f));
        }
        return Join("Hair", [.. parts]);
    }

    public static Vector3 Turn(AibouVertex vertex, float side)
    {
        Vector3 p = vertex.Position;
        if (vertex.TexCoord.X is > 5 and < 15)
        {
            p.Y -= .0032f * Math.Abs(side) * Smooth(1.575f, 1.54f, p.Y);
        }
        float near = Math.Max(0, Math.Sign(p.X) * side);
        if (near <= 0 || vertex.TexCoord.X < 5 || vertex.TexCoord.X >= 25)
        {
            return p;
        }
        double x = Math.Abs(p.X * 1000);
        float back = (float)(Table(Setback, x) * Table(Falloff, p.Y));
        float outwards = (float)Table(Outward, x) * Smooth(1.68f, 1.65f, p.Y);
        if (vertex.TexCoord.X > 15)
        {
            float lockDepth = (float)double.Lerp(Table(Locks.LockSide, p.Y), Table(Locks.LockSide, p.Y, 2), vertex.TexCoord.X - 20);
            back = 1000 * Math.Max(0, p.Z - lockDepth) * Smooth(1.692f, 1.672f, p.Y);
            outwards = float.Lerp(4 + .9f * back, 34, Smooth(1.42f, 1.47f, p.Y)) * Smooth(1.692f, 1.664f, p.Y);
        }
        return p + new Vector3(Math.Sign(side) * outwards, 0, -back) * (.001f * near);
    }
}
