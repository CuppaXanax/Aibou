// Adapted from Anime Pilot models/hair.ts and src/player/paint/hair.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;
using static Aibou.Modeling.Anime.HeadShape;

namespace Aibou.Modeling.Anime;

/// <summary>Cap radii, measured ribbon edges, optional back sheets and painted patches for one hairstyle.
/// Heights and depths in section tables are millimetres. Drawing scale is metres/pixel, baseline metres, baseline row.</summary>
public sealed class HairStyle(Vector3 mid, Vector3 navy, Vector3 ink, Vector3 lining, Vector3 drawing,
    double[][] toSide, double[][] toFront, double[][] toBack, double[][] line, float[][] crown,
    HairFringe? fringe = null, HairLocks? locks = null, HairCurtain? curtain = null)
{
    /// <summary>Additional lateral clearance per temple during shallow turns, in metres.</summary>
    public float QuarterEase { get; init; }

    private readonly double[][] sideRadii = Polar(toSide, mid.Y);
    private readonly double[][] frontRadii = Polar(toFront, mid.Y);
    private readonly double[][] backRadii = Polar(toBack, mid.Y);

    private float Highlight(int group, float x, float y)
    {
        if (group == 2)
        {
            x = 2 * x - 1;
        }
        else if (group != 1)
        {
            x = Math.Abs(x);
        }
        float[][] patches = group switch
        {
            0 => crown, 1 => fringe!.Highlights, 2 => locks!.Highlights, 3 => curtain!.Highlights, _ => []
        };
        float distance = 4;
        foreach (float[] row in patches)
        {
            float t = 2 * Math.Clamp((x - row[0]) / (row[1] - row[0]), 0, 1) - 1;
            float k = MathF.Pow(Math.Abs(t), 1.8f);
            float top = float.Lerp(row[3], t < 0 ? row[2] : row[4], k);
            float low = float.Lerp(row[6], t < 0 ? row[5] : row[7], k);
            float horizontal = Math.Max(row[0] - x, x - row[1]) * (group == 2 ? 4 : 19) - .32f;
            distance = Math.Min(distance, 1 + Math.Max(horizontal, Math.Max(y - top, low - y) / 9));
        }
        return Math.Max(0, distance);
    }

    private static double[][] Polar(double[][] rows, float center) =>
        [.. rows.Select(q => new[] { Math.Atan2(q[1], q[0] - center * 1000) * 180 / Math.PI, double.Hypot(q[0] - center * 1000, q[1]) / 1000 })];

    private float Reach(Vector3 direction)
    {
        float f = MathF.Acos(Math.Clamp(direction.Y, -1, 1)) * 180 / MathF.PI;
        double h = Math.Max(.00001, double.Hypot(direction.X, direction.Z));
        double s = Math.Abs(direction.X) / h;
        double c = Math.Abs(direction.Z) / h;
        float soft = direction.Z > 0 ? Smooth(28, 72, f) : 0;
        double e = direction.Z > 0 ? double.Lerp(2 + .1 * Smooth(5, 28, f), 1.5, soft) : 2 + .2 * Smooth(5, 35, f);
        static double Ease(double v, double k) => (double.Hypot(v, k) - k) / (double.Hypot(1, k) - k);
        double a = double.Lerp(s, Ease(s, .14), soft) / Table(sideRadii, f);
        double b = double.Lerp(c, Ease(c, .1), soft) / Table(direction.Z > 0 ? frontRadii : backRadii, f);
        float radius = (float)Math.Pow(Math.Pow(a, e) + Math.Pow(b, e), -1 / e) - .0012f;
        return float.Lerp((float)sideRadii[0][1] - .001f, radius, Smooth(0, 6, f));
    }

    private Vector3 Spot(double[] row)
    {
        Vector3 p = new((float)(row[0] * drawing.X), (float)(drawing.Y + (drawing.Z - row[1]) * drawing.X), 0);
        if (row.Length == 3)
        {
            p.Z = (float)row[2] / 1000;
            return p;
        }
        float low = 0;
        float high = (float)frontRadii.Max(row => row[1]) * 1.5f;
        for (int i = 0; i < 18; i++)
        {
            p.Z = (low + high) / 2;
            Vector3 delta = p - mid;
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

    private AibouMesh Strand(AibouMesh mesh, int group, float line, float start = .15f)
    {
        foreach (ref AibouVertex vertex in mesh.Vertices.AsSpan())
        {
            Vector3 p = vertex.Position;
            float u = vertex.TexCoord.X;
            float v = vertex.TexCoord.Y;
            float edge = Math.Min(u, 1 - u);
            float strength = line * Smooth(start, start + .09f, v) * (1 - Smooth(.034f, .067f, edge));
            Vector3 color = Vector3.Lerp(navy, ink, strength);
            if (group == 1)
            {
                float flank = Smooth(.07f, .20f, edge) * Smooth(.34f, .19f, edge) * Smooth(start, start + .12f, v);
                color = Vector3.Lerp(color, ink, flank * .18f);
            }
            float along = group switch { 1 => p.X * 10, 2 => u, _ => MathF.Atan2(p.X, -p.Z) };
            float distance = Highlight(group, along, p.Y * 1000);
            if (group == 3)
            {
                float shade = Smooth(.72f, .96f, v) * (1 - Smooth(.02f, .32f, edge));
                color = Vector3.Lerp(color, ink, shade * .56f);
            }
            vertex.TexCoord = new(group == 0 ? along : group * 10 + u, distance);
            vertex.TexCoord1 = new((float)AnimeKind.Hair, .55f + .08f * Smooth(start, start + .12f, v));
            vertex.Color = new(color, group == 1 ? .7f : .95f);
            float widen = Smooth(mid.Y - 0.135f, mid.Y - 0.035f, p.Y) * Smooth(mid.Y + 0.105f, mid.Y - 0.005f, p.Y);
            vertex.Position *= new Vector3(1 + .023f * widen, 1, 1 + .015f * widen);
            if (p.Z < 0)
            {
                vertex.Position.Z -= .002f * widen * Smooth(0, -.045f, p.Z);
            }
            if (group == 5)
            {
                vertex.Color = new(navy, 0);
            }
            else if (group == 4)
            {
                Vector3 inner = Vector3.Lerp(lining, navy, Smooth(mid.Y - .132f, mid.Y - .055f, p.Y));
                vertex.Color = new(Vector3.Lerp(inner, ink, strength), .85f);
            }
        }
        return mesh;
    }

    /// <summary>Builds the cap, fringe, paired locks and one lined curtain strip per tip.</summary>
    public AibouMesh Build(PartCache cache)
    {
        List<AibouMesh> parts = [];
        parts.Add(Strand(Grid(cache.Steps(124), cache.Steps(50), (u, v) =>
        {
            double a = (u * 2 - 1) * Math.PI;
            double f = Math.Max(.01, Table(line, Math.Abs(u * 2 - 1) * 180) * v) * Math.PI / 180;
            Vector3 d = new((float)(Math.Sin(f) * Math.Sin(a)), (float)Math.Cos(f), (float)(Math.Sin(f) * Math.Cos(a)));
            float tuck = .002f * Smooth(.92f, 1, (float)v) * Smooth(1.3f, 1.7f, (float)f);
            return mid + d * (Reach(d) + .001f - .003f * Smooth(.4f, .95f, (float)f) - tuck);
        }, wrap: true, flip: true), 0, 0));
        if (fringe is not null)
        {
            AddFringe(cache, parts, fringe);
        }
        if (locks is not null)
        {
            AddLocks(cache, parts, locks);
        }
        if (curtain is not null)
        {
            AddCurtain(cache, parts, curtain);
        }
        return Join("Hair", [.. parts]);
    }

    private void AddFringe(PartCache cache, List<AibouMesh> parts, HairFringe bangs)
    {
        if (bangs.Underside is { Length: > 1 } rows)
        {
            parts.Add(Strand(Grid(16, cache.Steps(24), (u, v) =>
            {
                double y = double.Lerp(rows[0][0], rows[^1][0], v);
                double angle = Math.Tau * u;
                double z = double.Lerp(Table(rows, y), Table(rows, y, 2), .5 + .5 * Math.Cos(angle));
                return new Vector3((float)(.7 * Math.Sin(angle)), (float)y, (float)z) * .001f;
            }, wrap: true), 5, 0));
        }
        for (int i = 0; i < bangs.Left.Length - 1; i++)
        {
            Vector3[] left = [.. bangs.Right[i].Select(q => Vector3.Normalize(Spot(q) - mid))];
            Vector3[] right = [.. bangs.Left[i + 1].Select(q => Vector3.Normalize(Spot(q) - mid))];
            parts.Add(Strand(Ribbon(left, right, cache.Steps(22), cache.Steps(52), (point, u, v) =>
            {
                Vector3 d = Vector3.Normalize(point);
                float lift = (i % 2 == 0 ? -.0003f : .0008f) * Smooth(.62f, .77f, (float)v);
                float arch = .002f * MathF.Sin((float)u * MathF.PI) * Smooth(.25f, .68f, (float)v);
                Vector3 p = mid + d * (Reach(d) + lift + arch);
                float gap = Smooth(.65f, .84f, (float)v) * Smooth(1, .963f, (float)v);
                p.X += ((float)u * 2 - 1) * (.0009f * Smooth(.86f, .68f, (float)v) - .00115f * gap);
                return p;
            }, flip: true), 1, .95f, (float)bangs.Comb[i][0]));
        }
    }

    private void AddLocks(PartCache cache, List<AibouMesh> parts, HairLocks pair)
    {
        Vector3[] inner = [.. pair.Inner.Select(Spot)];
        Vector3[] outer = [.. pair.Outer.Select(Spot)];
        for (int side = -1; side <= 1; side += 2)
        {
            parts.Add(Strand(Ribbon(inner, outer, cache.Steps(24), cache.Steps(70), (p, u, v) =>
            {
                Vector3 d = Vector3.Normalize(p - mid);
                float root = Smooth(mid.Y - .018f, mid.Y + .024f, p.Y);
                p = Vector3.Lerp(p, mid + d * (Reach(d) + .0035f * Smooth(mid.Y + 0.134f, mid.Y + 0.102f, p.Y)), root);
                float bend = .005f * MathF.Sin((float)u * MathF.PI) * Smooth(mid.Y + 0.118f, mid.Y + 0.005f, p.Y);
                p += new Vector3(bend, 0, bend + .004f * Smooth(mid.Y + 0.129f, mid.Y + 0.093f, p.Y));
                p.X -= .0035f * Smooth(mid.Y - 0.045f, mid.Y + 0.030f, p.Y);
                if (pair.Torso is { Length: > 0 } torso && p.Y < torso[^1][0])
                {
                    // Fit against the inside edge of the moving strand, not just the rest vertex.
                    double x = Math.Max(0, p.X - .02) / Table(torso, p.Y);
                    double skin = Table(torso, p.Y, 3) + Table(torso, p.Y, 2) * Math.Sqrt(Math.Max(0, 1 - x * x));
                    p.Z = Math.Max(p.Z, (float)skin + .018f);
                }
                p.X -= .005f * Smooth(mid.Y - .125f, mid.Y - .065f, p.Y) * Smooth(mid.Y + .02f, mid.Y - .025f, p.Y) * (1 - (float)u);
                float crownBlend = Smooth(mid.Y - .003f, mid.Y + .065f, p.Y);
                float relief = float.Lerp(.0015f, -.003f, Smooth(mid.Y + .106f, mid.Y + .125f, p.Y));
                p = Vector3.Lerp(p, mid + d * (Reach(d) + relief), crownBlend);
                p.X *= side;
                return p;
            }, flip: side > 0), 2, .94f));
        }
    }

    private void AddCurtain(PartCache cache, List<AibouMesh> parts, HairCurtain sheets)
    {
        var (drape, sleek, widest, tips, _) = sheets;
        for (int i = 0; i < tips.Length; i++)
        {
            Vector3 Curtain(double u, double v)
            {
                double taper = Smooth(.84f, 1, (float)v);
                double q = (i + double.Lerp(u, .5, taper) - tips.Length * .5) / (tips.Length * .5);
                double h = double.Lerp(drape[^1][0], tips[i], v);
                double a = Table(drape, h, 4) * Math.PI / 180;
                double w = Table(drape, h) * Table(sleek, h);
                double edge = Table(drape, h, 3);
                double back = Table(drape, h, 2);
                double near = Smooth((float)widest[0][0], (float)widest[0][0] + 80, (float)h);
                double wide = double.Lerp(edge + (back - edge) * Math.Cos(a) / (Math.Cos(a) - 1),
                    Math.Min(Table(widest, h), edge - 3), near);
                double angle = q * a;
                double z = Math.Abs(angle) > Math.PI / 2
                    ? wide + (edge - wide) * Math.Cos(angle) / Math.Cos(a)
                    : wide - (wide - back) * Math.Cos(angle);
                float blend = Smooth((float)drape[^1][0] - 95, (float)drape[^1][0], (float)h);
                Vector3 p = new Vector3((float)(w * Math.Sin(angle)), (float)h, (float)z) * .001f;
                p.X *= (1 - .09f * blend) * (1 - .92f * Smooth(.78f, 1, (float)v));
                p.Z *= 1 - .08f * blend;
                return p;
            }
            parts.Add(Strand(Grid(cache.Steps(14), cache.Steps(54), Curtain), 3, .83f));
            parts.Add(Strand(Grid(cache.Steps(10), cache.Steps(46), (u, v) =>
            {
                Vector3 p = Curtain(u, v);
                return new(p.X * .95f, p.Y, p.Z + .004f);
            }, flip: true), 4, .94f));
        }
    }

    internal Vector3 Turn(AibouVertex vertex, float side)
    {
        Vector3 p = vertex.Position;
        if (vertex.TexCoord.X is > 5 and < 15)
        {
            Vector3 drop = fringe!.ProfileDrop;
            p.Y -= drop.X * Smooth(mid.Y + .010f, mid.Y - .025f, p.Y);
            p.Z -= drop.Y * Smooth(mid.Y + .042f, mid.Y - .015f, p.Y) * Smooth(drop.Z, 0, Math.Abs(p.X));
        }
        if (vertex.TexCoord.X is > 15 and < 25 && p.X * side < 0)
        {
            float root = Smooth(mid.Y + .015f, mid.Y + .095f, p.Y);
            return p - Vector3.Normalize(p - mid) * (.005f * root);
        }
        float near = Math.Max(0, Math.Sign(p.X) * side);
        if (near <= 0 || vertex.TexCoord.X < 5 || vertex.TexCoord.X >= 25)
        {
            return p;
        }
        double x = Math.Abs(p.X * 1000);
        float back;
        float outwards;
        if (vertex.TexCoord.X > 15)
        {
            double[][] lockSide = locks!.Profile;
            float lockDepth = (float)double.Lerp(Table(lockSide, p.Y), Table(lockSide, p.Y, 2), vertex.TexCoord.X - 20);
            float free = Smooth(mid.Y + .12f, mid.Y + .085f, p.Y);
            float chest = locks.Torso is { Length: > 0 } torso ? Smooth((float)torso[^1][0] - .12f, (float)torso[^1][0], p.Y) : 1;
            back = 1000 * Math.Max(0, p.Z - lockDepth) * free * chest;
            outwards = float.Lerp(4 + .9f * back, locks.ProfileFlare, Smooth(mid.Y - .145f, mid.Y - .095f, p.Y)) * free;
            // Keep a turning lock on the scalp rather than translating its root through the cap.
            float fit = Smooth(mid.Y - .035f, mid.Y + .035f, p.Y) * free;
            if (fit > 0)
            {
                Vector3 onCap = new(0, p.Y - mid.Y, p.Z - mid.Z - back * .001f);
                float low = 0;
                float high = (float)sideRadii[0][1];
                for (int step = 0; step < 12; step++)
                {
                    onCap.X = (low + high) * .5f;
                    if (onCap.Length() < Reach(Vector3.Normalize(onCap)) + .002f)
                    {
                        low = onCap.X;
                    }
                    else
                    {
                        high = onCap.X;
                    }
                }
                outwards = float.Lerp(outwards, 1000 * onCap.X - (float)x, fit);
            }
        }
        else
        {
            back = (float)(Table(fringe!.Setback, x) * Table(fringe.Falloff, p.Y));
            outwards = (float)Table(fringe.Outward, x) * Smooth(mid.Y + .115f, mid.Y + .085f, p.Y);
        }
        return p + new Vector3(Math.Sign(side) * outwards, 0, -back) * (.001f * near);
    }
}
