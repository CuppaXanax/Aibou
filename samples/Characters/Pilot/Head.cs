// Anime Pilot models/head.ts and src/player/toon.ts (MIT). Model metres; features use the original drawing's mm.
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Modeling;
using Aibou.Rendering.Anime;
using static Aibou.Modeling.Forms;

namespace Pilot;

internal static class Head
{
    private const float Lift = .038f;
    private const float Scale = 1.12f;
    private static readonly Vector3 Pivot = new(0, 1.446f, -.006f);

    public static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double Bare(double x, double y, double z)
    {
        double ax = Math.Abs(x);
        double front = Table(Skull.Sections, y, 2);
        if (z > .03 && y >= Skull.Profile[0][0] && y <= Skull.Profile[^1][0])
        {
            double q = ax / Table(Skull.Profile, y, 2);
            if (q < 1)
            {
                z -= Math.Max(0, Table(Skull.Profile, y) - front) * (1 - q * q) * (1 - q * q) * Smooth(.03f, .05f, (float)z);
            }
        }
        double yy = Math.Clamp(y, Skull.Sections[0][0], Skull.Sections[^1][0]);
        double w = Table(Skull.Sections, yy);
        double middle = Table(Skull.Sections, yy, 4);
        double d = z > middle ? front - middle : middle - Table(Skull.Sections, yy, 3);
        double e = z > middle ? Table(Skull.Sections, yy, 5) : 2;
        double a = ax / w;
        double b = Math.Abs(z - middle) / d;
        double l = Math.Pow(Math.Pow(a, e) + Math.Pow(b, e), 1 / e);
        double distance = -Math.Min(w, d);
        if (l > .0001)
        {
            double slope = Math.Pow(l, 1 - e) * double.Hypot(Math.Pow(a, e - 1) / w, Math.Pow(b, e - 1) / d);
            distance = (l - 1) / Math.Max(1e-6, slope);
        }
        return y == yy ? distance : double.Hypot(Math.Max(0, distance), y - yy);
    }

    private static double Ear(double x, double y, double z)
    {
        double up = y - 1.4848;
        double back = z + .0176;
        double width = .0143 * (1 + .14 * Math.Clamp(up / .0245, -1, 1)) - .0042;
        double a = (back + .24 * up) / width;
        double b = up / .0203;
        double l = double.Hypot(a, b);
        double rim = l < .01 ? -width : l * (l - 1) / double.Hypot(a / width, b / .0203);
        return double.Hypot(Math.Max(0, rim), (Math.Abs(x) - .0725 + .55 * back - .1 * up) / 1.14) - .0042;
    }

    public static AibouMesh Build(PartCache cache)
    {
        AibouMesh face = Solids.Carve(Bare, new(-.1f, 1.39f, -.12f), new(.1f, 1.635f, .11f), cache.Cell(.0023));
        AibouMesh ears = Solids.Carve(Ear, new(-.1f, 1.45f, -.05f), new(.1f, 1.52f, .015f), cache.Cell(.0013));
        foreach (AibouMesh part in new[] { face, ears })
        {
            foreach (ref AibouVertex vertex in part.Vertices.AsSpan())
            {
                Vector3 p = vertex.Position;
                float front = Smooth(.01f, .04f, p.Z);
                Vector3 n = Vector3.Normalize(p - new Vector3(0, 1.48f, -.06f));
                vertex.Normal = Vector3.Normalize(Vector3.Lerp(vertex.Normal, n, .9f * front * Smooth(-.92f, -.55f, vertex.Normal.Y)));
                float warmth = Math.Max(1 - front, Smooth(.15f, 1.1f, new Vector2(p.X / .06f, (p.Y - 1.45f) / .07f).Length()));
                Vector3 color = Vector3.Lerp(FaceDrawing.Linear(0xffebda), FaceDrawing.Linear(0xffe0d1), warmth);
                float open = .8f - .03f * Math.Clamp(.5f + 125 * ((float)Table(Skull.Shaded, p.Z) - p.Y), 0, 1);
                if (part == ears)
                {
                    vertex.TexCoord = Features.Drawing.UV(new(90 + (p.Z + .0176f) * 1000, p.Y * 1000));
                    open = .8f;
                }
                else if (p.Z >= 0)
                {
                    vertex.TexCoord = Features.Drawing.UV(new(p.X * 1000, p.Y * 1000));
                }
                vertex.TexCoord1 = new((float)AnimeKind.Face, open);
                float feature = Smooth(.022f, .009f, Math.Abs(p.X)) * Smooth(1.422f, 1.434f, p.Y) * front;
                vertex.Color = new(color, .78f * (1 - feature));
                vertex.Position = Pivot + (p + Vector3.UnitY * Lift - Pivot) * Scale;
            }
        }
        return Join("Head", face, ears);
    }

    // Stamp a small contact shadow from the fringe in front-plane millimetres.
    public static void ShadeFringe(AibouMesh face, AibouMesh hair)
    {
        const int Width = 190;
        const int Height = 140;
        float[] shade = new float[Width * Height];
        foreach (ref AibouVertex v in hair.Vertices.AsSpan())
        {
            if (v.TexCoord.X < 5 || v.TexCoord.X > 15)
            {
                continue;
            }
            float x = v.Position.X * 1000 + Width / 2;
            float y = (v.Position.Y - 1.49f) * 1000;
            for (int row = (int)y - 8; row <= (int)y + 8; row++)
            {
                for (int col = (int)x - 8; col <= (int)x + 8; col++)
                {
                    if ((uint)col >= Width || (uint)row >= Height)
                    {
                        continue;
                    }
                    int i = row * Width + col;
                    float distance = float.Hypot(x - col, y - row);
                    shade[i] = Math.Max(shade[i], 1 - distance / 8);
                }
            }
        }
        foreach (ref AibouVertex v in face.Vertices.AsSpan())
        {
            int x = (int)MathF.Round(v.Position.X * 1000) + Width / 2;
            int y = (int)MathF.Round((v.Position.Y - 1.49f) * 1000);
            if ((uint)x < Width && (uint)y < Height && v.Position.Z > .05f)
            {
                float shadow = shade[y * Width + x] * Smooth(.068f, .059f, Math.Abs(v.Position.X));
                v.TexCoord1.Y = Math.Min(v.TexCoord1.Y, .8f - .03f * shadow);
            }
        }
    }

    public static Vector3 Turn(AibouVertex vertex, float side)
    {
        Vector3 p = vertex.Position;
        Vector3 local = (p - Pivot) / Scale + Pivot;
        float y = (local.Y - Lift) * 1000;
        float x = Math.Abs(local.X * 1000);
        if (side == 0 || y < 1424 || y > 1590 || x > 90 || vertex.TexCoord == default || local.Z < 0)
        {
            return p;
        }
        float part = Math.Abs(side) * (side * local.X < 0 ? Smooth(.86f, 1, Math.Abs(side)) : 1);
        float o = x - 19.4f;
        float m = x - 14;
        float eye = 70.8f - (o < 0 ? 1.6f * o : .356f * o + .0089f * o * o);
        float mouth = 68.7f - (m < 0 ? .98f * m : .45f * m + .008f * m * m) + 2 * Math.Max(0, 6 - x);
        float most = float.Lerp(mouth, eye, Smooth(1438, 1462, y)) + 1.1f * Math.Max(0, y - 1516);
        p.Z -= part * Math.Max(0, local.Z * 1000 - most) * Smooth(1424, 1431, y) * .001f * Scale;
        return p;
    }
}
