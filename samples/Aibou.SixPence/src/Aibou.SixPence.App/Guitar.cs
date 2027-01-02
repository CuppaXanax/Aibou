using System.Numerics;
using Aibou.Core.Math;

namespace SixPence;

public sealed partial class Game
{
    // Scan convert closed Catmull-Rom outlines just once; the overlay batches the strips.
    readonly record struct Strip(float X, float Y, float Width);
    static Strip[] Shape(params Vector2[] knots)
    {
        List<Vector2> points = [];
        int n = knots.Length;
        for (int i = 0; i < n; i++)
        {
            var a = knots[(i + n - 1) % n];
            var b = knots[i];
            var c = knots[(i + 1) % n];
            var d = knots[(i + 2) % n];
            for (int k = 0; k < 16; k++)
            {
                float t = k / 16f;
                points.Add(.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t));
            }
        }
        List<Strip> strips = [];
        List<float> xs = [];
        for (int y = 95; y < 485; y++)
        {
            xs.Clear();
            var p = points[^1];
            foreach (var q in points)
            {
                if ((p.Y > y) != (q.Y > y))
                {
                    xs.Add(p.X + (q.X - p.X) * (y - p.Y) / (q.Y - p.Y));
                }

                p = q;
            }
            xs.Sort();
            for (int i = 1; i < xs.Count; i += 2)
            {
                strips.Add(new(xs[i - 1], y, xs[i] - xs[i - 1]));
            }
        }
        return strips.ToArray();
    }
    static readonly Strip[] Body = Shape(new(691, 144), new(751, 124), new(817, 126), new(921, 153),
        new(1057, 108), new(1162, 125), new(1222, 190), new(1238, 276), new(1219, 365), new(1168, 430),
        new(1075, 461), new(992, 446), new(900, 402), new(824, 426), new(760, 412), new(731, 382),
        new(747, 367), new(784, 370), new(803, 349), new(769, 310), new(771, 239), new(809, 193),
        new(782, 171), new(718, 173));
    static readonly Strip[] Guard = Shape(new(807, 148), new(914, 172), new(983, 157), new(1046, 182),
        new(1074, 228), new(1070, 303), new(1160, 340), new(1157, 393), new(1111, 426), new(1037, 423),
        new(912, 380), new(810, 390), new(832, 334), new(815, 274), new(835, 203));
    static readonly Strip[] Crown = Shape(new(38, 276), new(68, 227), new(172, 228), new(211, 245),
        new(211, 307), new(175, 324), new(70, 325));
    static readonly Color4 Chrome = new(.76f, .79f, .79f), Steel = new(.37f, .4f, .45f),
        Wood = new(.16f, .089f, .074f), Ivory = new(.96f, .846f, .64f);
    readonly float[] energy = new float[6];

    void Disc(float x, float y, int r, Color4 c)
    {
        for (int i = -r; i <= r; i++)
        {
            float half = MathF.Sqrt(r * r - i * i);
            Rect(x - half, y + i, 2 * half + 1, 1.2f, c);
        }
    }
    void Line(float x, float y, float x2, float y2, float thickness, Color4 c)
    {
        int pieces = Math.Max(1, (int)MathF.Ceiling(Math.Max(Math.Abs(y2 - y), Math.Abs(x2 - x)) * .5f));
        for (int i = 0; i < pieces; i++)
        {
            Rect(x + (x2 - x) * i / pieces, y + (y2 - y) * i / pieces, thickness, thickness, c);
        }
    }
    static float FretX(int fret) => 1044 - 836 * MathF.Pow(2, -fret / 12f);
    void Guitar()
    {
        foreach (var s in Body)
        {
            Rect(s.X, s.Y + 9, s.Width, 2, Black);
        }

        foreach (var s in Body)
        {
            float sheen = .46f + .29f * MathF.Sin(s.Y * .015f - 1.16f) + .018f * MathF.Sin(.7f * s.Y);
            Rect(s.X, s.Y, s.Width, 1.3f, Ivory);
            if (s.Width > 9)
            {
                Rect(s.X + 4, s.Y, s.Width - 8, 1.3f, new(sheen, .043f + .085f * sheen, .052f + .057f * sheen));
            }
        }
        foreach (var s in Guard)
        {
            Rect(s.X, s.Y, s.Width, 1.35f, Black);
        }

        foreach (var s in Crown)
        {
            Rect(s.X, s.Y, s.Width, 1.35f, Ivory);
            if (s.Width > 6)
            {
                Rect(s.X + 3, s.Y, s.Width - 6, 1.35f, new(.44f, .067f, .054f));
            }
        }
        for (int i = 0; i < 6; i++)
        {
            int x = 78 + 43 * (i % 3), y = i < 3 ? 244 : 308;
            Rect(x - 4, i < 3 ? y - 29 : y, 9, 29, Steel);
            Rect(x - 12, i < 3 ? 209 : 331, 25, 11, Chrome);
            Disc(x, y, 9, Chrome);
            Disc(x, y, 5, Black);
            Line(x, y, 208, 246 + 12 * i, 2, Chrome);
        }
        Label(76, 269, "SP  /  24", Ivory, 1.5f);
        Rect(206, 236, 628, 80, Ivory);
        Rect(212, 239, 621, 74, Wood);
        for (int i = 1; i <= 24; i++)
        {
            float x = FretX(i);
            Rect(x - 1, 239, 2, 74, Chrome);
            if (i is 3 or 5 or 7 or 9 or 12 or 15 or 17 or 19 or 21 or 24)
            {
                float mid = (x + FretX(i - 1)) / 2;
                if (i % 12 == 0)
                { Disc(mid, 258, 4, Ivory); Disc(mid, 294, 4, Ivory); }
                else
                {
                    Disc(mid, 276, 4, Ivory);
                }
            }
        }
        for (int i = 0; i < 3; i++)
        {
            int x = i == 0 ? 843 : i == 1 ? 919 : 999;
            Rect(x - 15, 216, 30, 120, Steel);
            Rect(x - 13, 218, 26, 116, Chrome);
            Rect(x - 10, 221, 20, 110, Black);
            for (int j = 0; j < 6; j++)
            {
                Disc(x, 246 + j * 12, 4, Chrome);
            }

            bool on = (rig.Switches & (1 << i)) != 0;
            bool flipped = (rig.Switches & (8 << i)) != 0;
            Rect(x - 8, 194, 16, 10, on ? Mint : Edge);
            Rect(x - 11, 345, 22, 28, Steel);
            Rect(x - 8, 347, 16, 24, Black);
            Rect(x - 7, on ? 347 : 361, 14, 10, flipped ? Gold : Chrome);
        }
        Rect(1036, 229, 19, 94, Steel);
        Rect(1080, 222, 102, 108, Black);
        Rect(1084, 226, 94, 100, Steel);
        Rect(1089, 230, 84, 92, Chrome);
        Rect(1107, 236, 59, 80, Edge);
        for (int i = 0; i < 6; i++)
        {
            var str = rig.Strings[i];
            float y = 246 + 12 * i;
            float x = FretX(str.Fret);
            Rect(1039, y - 5, 13, 10, Chrome);
            Rect(1045, y, 53, 1.7f, Black);
            energy[i] = Math.Max(energy[i] * .94f, Math.Abs(str.Motion));
            float amp = Math.Min(5, energy[i] * 12);
            if (str.Held)
            {
                Disc(x - 5, y, 6, Gold);
            }

            Rect(206, y, x - 206, 1.35f, Steel);
            float w = (1044 - x) / 155;
            float wave = MathF.Sin(Environment.TickCount64 * .033f + i) * amp;
            for (int k = 0; k < 155; k++)
            {
                float t = k / 155f;
                Rect(x + k * w, y + wave * MathF.Sin(MathF.PI * t), w + .3f, 2.1f - i * .18f, str.Held ? Mint : Chrome);
            }
        }
        for (int i = 0; i < 2; i++)
        {
            int x = 1050 + i * 66, y = 394 - i * 17;
            Disc(x, y, 21, Steel);
            Disc(x, y, 18, Black);
            Disc(x, y, 12, Chrome);
            float a = (i == 0 ? rig.GuitarVolume : rig.Drive) * 4.7f - 3.9f;
            Line(x, y, x + 14 * MathF.Cos(a), y + 14 * MathF.Sin(a), 3, Black);
        }
        Disc(1096, 316, 10, Black);
        Disc(1096, 316, 7, Ivory);
        float arm = 337 - rig.Arm * 12;
        Line(1094, 314, 988, arm, 5, Chrome);
        Line(988, arm, 914, arm - 20, 7, Ivory);
    }
}
