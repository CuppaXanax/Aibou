// Anime Pilot models/head.ts and src/player/toon.ts (MIT). Model metres; features use the original drawing's mm.
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Modeling;
using static Aibou.Modeling.Forms;

using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Measured skull sections, profile, underside, ears and cheek limits in the face drawing's rest space.</summary>
public sealed record HeadShape(double[][] Sections, double[][] Profile, double[][] Shaded,
    Vector3 Pivot, float Scale, float Lift, Vector3 EarCenter, Vector2 EarRadii, float Rim,
    Vector2 EarAtlas, Vector3 Skin, Vector3 Blush, double[][] Cheek, Vector2 Forehead,
    Vector2 CheekRange, Vector2 JawBlend, Vector2 FringeCenter)
{
    internal static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private double Bare(double x, double y, double z)
    {
        double ax = Math.Abs(x);
        double front = Table(Sections, y, 2);
        double yy = Math.Clamp(y, Sections[0][0], Sections[^1][0]);
        double w = Table(Sections, yy);
        double middle = Table(Sections, yy, 4);
        double d = z > middle ? front - middle : middle - Table(Sections, yy, 3);
        double e = z > middle ? Table(Sections, yy, 5) : 2;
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

    internal float ProfileOffset(Vector3 position)
    {
        Vector3 p = (position - Pivot) / Scale + Pivot;
        double y = p.Y - Lift;
        if (p.Z <= .03f || y < Profile[0][0] || y > Profile[^1][0])
        {
            return 0;
        }
        double x = p.X / Table(Profile, y, 2);
        double weight = Math.Max(0, 1 - x * x);
        return (float)(Math.Max(0, Table(Profile, y) - Table(Sections, y, 2)) * weight * weight * Scale);
    }

    private double Ear(double x, double y, double z)
    {
        double up = y - EarCenter.Y;
        double back = z - EarCenter.Z;
        double width = EarRadii.X * (1 + .14 * Math.Clamp(up / EarRadii.Y, -1, 1)) - Rim;
        double a = (back + .24 * up) / width;
        double b = up / (EarRadii.Y - Rim);
        double l = double.Hypot(a, b);
        double rim = l < .01 ? -width : l * (l - 1) / double.Hypot(a / width, b / (EarRadii.Y - Rim));
        return double.Hypot(Math.Max(0, rim), (Math.Abs(x) - EarCenter.X + .55 * back - .1 * up) / 1.14) - Rim;
    }

    /// <summary>Carves a face and a mirrored ear pair and assigns face atlas coordinates.</summary>
    public AibouMesh Build(PartCache cache, FaceDrawing drawing)
    {
        float radius = (float)Sections.Max(q => q[1]) + .015f;
        float back = (float)Sections.Min(q => q[3]) - .015f;
        float frontDepth = (float)Math.Max(Profile.Max(q => q[1]), Sections.Max(q => q[2])) + .015f;
        Vector3 pad = new(EarCenter.X + EarRadii.X + .012f, EarRadii.Y + .01f, EarRadii.X + .015f);
        Vector3 earOrigin = EarCenter with { X = 0 };
        AibouMesh face = Solids.Carve(Bare, new(-radius, (float)Sections[0][0] - .01f, back), new(radius, (float)Sections[^1][0] + .01f, frontDepth), cache.Cell(.0023));
        AibouMesh ears = Solids.Carve(Ear, earOrigin - pad, earOrigin + pad, cache.Cell(.0013));
        foreach (AibouMesh part in new[] { face, ears })
        {
            foreach (ref AibouVertex vertex in part.Vertices.AsSpan())
            {
                Vector3 p = vertex.Position;
                float front = Smooth(.01f, .04f, p.Z);
                Vector3 n = Vector3.Normalize(p - new Vector3(0, EarCenter.Y, -.06f));
                vertex.Normal = Vector3.Normalize(Vector3.Lerp(vertex.Normal, n, .9f * front * Smooth(-.92f, -.55f, vertex.Normal.Y)));
                float warmth = Math.Max(1 - front, Smooth(.15f, 1.1f, new Vector2(p.X / .06f, (p.Y - Pivot.Y) / .07f).Length()));
                Vector3 color = Vector3.Lerp(Skin, Blush, warmth);
                float open = .8f - .03f * Math.Clamp(.5f + 125 * ((float)Table(Shaded, p.Z) - p.Y), 0, 1);
                if (part == ears)
                {
                    vertex.TexCoord = drawing.UV(new(EarAtlas.X + (p.Z - EarCenter.Z) * 1000, EarAtlas.Y + (p.Y - EarCenter.Y) * 1000));
                    open = .8f;
                }
                else if (p.Z >= 0)
                {
                    vertex.TexCoord = drawing.UV(new(p.X * 1000, p.Y * 1000));
                }
                vertex.TexCoord1 = new((float)AnimeKind.Face, open);
                float feature = Smooth(.022f, .009f, Math.Abs(p.X)) * Smooth(.012f, .025f, p.Y - (float)Sections[0][0]) * front;
                vertex.Color = new(color, 1 - .30f * feature);
                vertex.Position = Pivot + (p + Vector3.UnitY * Lift - Pivot) * Scale;
            }
        }
        return Join("Head", face, ears);
    }

    /// <summary>Projects the bangs onto the face once in rest space.</summary>
    public void ShadeFringe(AibouMesh face, AibouMesh hair)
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
            float x = (v.Position.X - FringeCenter.X) * 1000 + Width / 2;
            float y = (v.Position.Y - FringeCenter.Y) * 1000;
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
            float x = (v.Position.X - FringeCenter.X) * 1000 + Width / 2;
            float y = (v.Position.Y - FringeCenter.Y) * 1000;
            if (x >= 0 && x < Width - 1 && y >= 0 && y < Height - 1 && v.Position.Z > .05f)
            {
                int index = (int)y * Width + (int)x;
                float a = float.Lerp(shade[index], shade[index + 1], x % 1);
                float b = float.Lerp(shade[index + Width], shade[index + Width + 1], x % 1);
                float shadow = float.Lerp(a, b, y % 1) * Smooth(.068f, .059f, Math.Abs(v.Position.X));
                v.TexCoord1.Y = Math.Min(v.TexCoord1.Y, .8f - .03f * shadow);
            }
        }
    }

    internal Vector3 Turn(AibouVertex vertex)
    {
        Vector3 p = vertex.Position;
        Vector3 local = (p - Pivot) / Scale + Pivot;
        float y = (local.Y - Lift) * 1000;
        float x = Math.Abs(local.X * 1000);
        if (y < CheekRange.X || y > CheekRange.Y || x > Cheek[^1][0] || vertex.TexCoord == default || local.Z < 0)
        {
            return p;
        }
        float eye = (float)Table(Cheek, x);
        float mouth = (float)Table(Cheek, x, 2);
        float most = float.Lerp(mouth, eye, Smooth(JawBlend.X, JawBlend.Y, y)) + Forehead.Y * Math.Max(0, y - Forehead.X);
        p.Z -= Math.Max(0, local.Z * 1000 - most) * Smooth(CheekRange.X, CheekRange.X + 7, y) * .001f * Scale;
        return p;
    }
}
