// Curve deformation and eye layers adapted from Anime Pilot src/player/face.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;
using Aibou.Shaders;

using Aibou.Rendering.Anime;

namespace Aibou.Modeling.Anime;

/// <summary>Front-plane artwork in drawing units. Eye contours are relative to the eye; brow, mouth and nose are absolute.</summary>
public sealed record FaceDrawing(
    Vector2 Origin, Vector2 Extent, Vector2 Eye, Vector2 Iris, Vector2 Pupil,
    Vector2[] Upper, Vector2[] Lower, Vector2[] Lash, Vector2[][] Tufts, Vector2[] Crease,
    Vector2[] Brow, Vector2[] Mouth, Vector2[] Nose, FacePalette Colors)
{
    /// <summary>Additional front-plane contours: zero width fills the polygon, positive width draws a stroke.</summary>
    public (Vector2[] Points, float Width, int Color)[] Details { get; init; } = [];

    /// <summary>Small mirrored lashes relative to the eye, hidden when the lid closes.</summary>
    public (Vector2 Start, Vector2 End, float Width)[] LowerLashes { get; init; } = [];

    /// <summary>Builds the two immutable lid layers once. Motion is evaluated by the surface, not this painter.</summary>
    public AibouTexture Atlas(int width = 1024)
    {
        AibouTexture open = Draw(default, width);
        AibouTexture shut = Draw(new(1, 0, 0, default), width);
        return new()
        {
            Name = "Expression atlas", Width = open.Width, Height = 2 * open.Height,
            RgbaPixels = [.. open.RgbaPixels, .. shut.RgbaPixels], GenerateMips = false
        };
    }

    /// <summary>Maps front-plane coordinates into the drawing atlas.</summary>
    public Vector2 UV(Vector2 point) => Vector2.Clamp((point - Origin) / Extent, new(.001f), new(.999f));

    /// <summary>Converts packed sRGB to linear RGB.</summary>
    public static Vector3 Linear(int rgb)
    {
        static float Channel(int value)
        {
            float x = (value & 255) / 255f;
            return x <= .04045f ? x / 12.92f : MathF.Pow((x + .055f) / 1.055f, 2.4f);
        }
        return new(Channel(rgb >> 16), Channel(rgb >> 8), Channel(rgb));
    }

    /// <summary>Rasterizes one expression for offline use. For a live actor, use <see cref="Atlas"/> instead.</summary>
    public AibouTexture Draw(FaceExpression expression, int width = 1024)
    {
        int height = (int)Math.Ceiling(width * Extent.Y / Extent.X);
        Canvas canvas = new(width, height, Origin, Extent);
        float closed = Math.Clamp(expression.Closed, 0, 1);
        float slant = expression.Slant.X;
        float shift = 8 * Math.Clamp(slant, 0, .7f);
        float noseOpacity = 1 - Smooth(1.06f, 1.19f, Math.Abs(slant));
        canvas.Polygon([.. Nose.Select(p => new Vector2(p.X * (1 + .8f * Math.Min(.6f, Math.Abs(slant))) + shift, p.Y))],
            Colors.Nose, noseOpacity);
        Vector2 tip = Nose.MinBy(p => p.Y) + new Vector2(shift, 0);
        canvas.Stroke([tip, tip + new Vector2(1, -2.5f)], .85f, .35f, Colors.Mouth, noseOpacity);
        foreach (float side in new[] { -1f, 1f })
        {
            float aside = Math.Max(0, side * expression.Side);
            float opacity = 1 - Math.Max(expression.Behind, Smooth(.74f, .88f, -side * expression.Side));
            Vector2 Mirror(Vector2 p) => new(side * p.X, p.Y);
            Vector2 Place(Vector2 p) => Mirror(Eye + p);
            Vector2 Lid(Vector2 p, bool lower)
            {
                float x = p.X;
                float rise = aside * (2.9f + (x > 4 ? .0125f : .006f) * (x - 4) * (x - 4));
                if (lower)
                {
                    rise = float.Lerp(3.4f * aside * Smooth(-1, 13, x), rise, Smooth(-5, 3, p.Y));
                    rise += 1.1f * expression.Smile * Smooth(2, 9, -p.Y);
                }
                x += 3.4f * aside * Smooth(3, 13, -x);
                return Place(new(x, float.Lerp(p.Y + rise, -7.6f + .018f * x * x, closed)));
            }
            Vector2[] lower = [.. Lower.Select(p => Lid(p, true))];
            Vector2[] opening = [.. Upper.Select(p => Lid(p, false)), .. lower];
            Vector2[] lashes = [.. Lash.Select(p =>
            {
                float near = Smooth(.1f, .5f, side * slant) * (1 - aside);
                float far = Smooth(.35f, .75f, -side * slant);
                float x = p.X - (.34f * near - .22f * far) * Math.Max(0, p.X - 17);
                float rise = aside * (2.9f + (x > 4 ? .0125f : .006f) * (x - 4) * (x - 4));
                return Place(new(x, float.Lerp(p.Y + rise, -7.6f + .018f * x * x + p.Y * .25f, closed)));
            })];
            canvas.Polygon(opening, Colors.White, opacity * (1 - Smooth(.86f, 1, closed)), p =>
                EyeColor(Mirror(p) - Eye, side, aside, expression));
            canvas.Stroke(lower, .9f, .3f, Colors.Mouth, opacity * .65f * (1 - closed));
            canvas.Polygon(lashes, Colors.Ink, opacity);
            foreach (var line in LowerLashes)
            {
                canvas.Stroke([Lid(line.Start, true), Lid(line.End, true)], line.Width, line.Width,
                    Colors.Ink, opacity * (1 - closed));
            }
            foreach (Vector2[] tuft in Tufts)
            {
                canvas.Stroke([.. tuft.Select(p => Lid(p, false))], 2.3f, .08f, Colors.Ink, opacity);
            }
            canvas.Stroke([.. Crease.Select(p => Place(p + new Vector2(0, 3 * aside - 10 * closed)))],
                .45f, 1, Colors.Mouth, opacity * .8f);
            canvas.Stroke([.. Brow.Select(p => Mirror(p + new Vector2(0, 3.2f * aside - 1.2f * closed)))],
                2.5f, .4f, Colors.Brow, opacity);
            Vector2[] mouth = [.. Mouth.Select((p, i) =>
            {
                float t = (float)i / (Mouth.Length - 1);
                return Mirror(p + expression.Smile * new Vector2(1.2f * t, 2.6f * t * t - .5f));
            })];
            canvas.Stroke(mouth, 1.15f, .85f, Colors.Mouth, 1 - Smooth(.85f, 1.15f, -side * slant));
        }
        foreach ((Vector2[] points, float line, int color) in Details)
        {
            if (line == 0)
            {
                canvas.Polygon(points, color, 1);
            }
            else
            {
                canvas.Stroke(points, line, line, color, 1);
            }
        }
        return new() { Name = "Face", Width = (uint)width, Height = (uint)height, RgbaPixels = canvas.Data, GenerateMips = false };
    }

    private int EyeColor(Vector2 p, float side, float aside, FaceExpression expression)
    {
        float brim = 1.4f + .1f * p.X - .0095f * p.X * p.X - 12 * expression.Closed + 4.4f * aside;
        const float UpperLid = 8;
        float slim = float.Lerp(1, .61f + .01f * Math.Clamp(p.Y, -11, UpperLid), aside);
        Vector2 deep = new Vector2(p.X * side / slim, p.Y) - expression.Slant * new Vector2(1.1f, .9f);
        Vector2 front = deep - expression.Slant * new Vector2(3.2f, 2.4f);
        float r = ((deep - new Vector2(0, 1.4f)) / Iris).Length();
        int color = p.Y > brim ? Colors.LidShade : Colors.White;
        if (r < 1)
        {
            float y = deep.Y + .015f * deep.X * deep.X;
            color = y switch
            {
                > 4 => Colors.IrisTop,
                > .1f => Colors.IrisMiddle,
                > -4.2f => Colors.IrisLower,
                _ => Colors.IrisBottom
            };
            if (r > .89f)
            {
                color = Colors.Rim;
            }
            else if (Math.Abs(deep.X + Math.Clamp(expression.Slant.X, -1, 1) * 2.4f) < 3.4f - .45f * (7.6f + deep.Y) &&
                deep.Y < -7.6f)
            {
                color = Blend(Colors.IrisBottom, Colors.Gleam, .37f);
            }
            else if (new Vector2((Math.Abs(deep.X) - 5.3f) / 1.7f, deep.Y + 5.7f).LengthSquared() < 1)
            {
                color = Blend(Colors.IrisBottom, Colors.Gleam, .5f);
            }
            if (((deep + new Vector2(0, .6f)) / Pupil).LengthSquared() < 1)
            {
                color = Colors.Pupil;
            }
        }
        Vector2 mid = deep - expression.Slant * new Vector2(1.4f, 1);
        float turn = expression.Slant.X * 5.2f + expression.Slant.Y * 3.1f;
        Vector2 spark = front - new Vector2(-6.3f, 2.2f);
        if ((spark / new Vector2(2.25f, 1.85f)).LengthSquared() < 1 ||
            (r < 1 && (Vector2.DistanceSquared(mid, new(5.6f, -5.2f)) < .8f + .6f * MathF.Sin(turn + .6f) ||
            Vector2.DistanceSquared(mid, new(-5.8f, -4.6f)) < .6f + .5f * MathF.Sin(turn * 1.4f + 2.6f))))
        {
            return Colors.Gleam;
        }
        float star = MathF.Sqrt(Math.Abs(spark.X) / 9.5f) + MathF.Sqrt(Math.Abs(spark.Y) / 9.5f);
        float glint = MathF.Sin(turn * .65f);
        return Blend(color, Colors.Gleam, Smooth(1, 0, star) * glint * glint);
    }

    private static int Blend(int a, int b, float t)
    {
        static int Channel(int x, int y, float weight) => (int)float.Lerp(x & 255, y & 255, weight);
        return Channel(a >> 16, b >> 16, t) << 16 | Channel(a >> 8, b >> 8, t) << 8 | Channel(a, b, t);
    }

    private static float Smooth(float a, float b, float value)
    {
        float t = Math.Clamp((value - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Reads a linear decal value from a CPU-side expression texture.</summary>
    public static Float4 Sample(AibouTexture texture, Float2 uv)
    {
        int x = Math.Clamp((int)(uv.x * texture.Width), 0, (int)texture.Width - 1);
        int y = Math.Clamp((int)(uv.y * texture.Height), 0, (int)texture.Height - 1);
        int i = 4 * (y * (int)texture.Width + x);
        byte[] data = texture.RgbaPixels;
        Vector3 c = Linear(data[i] << 16 | data[i + 1] << 8 | data[i + 2]);
        return new(c.X, c.Y, c.Z, data[i + 3] / 255f);
    }

    private sealed class Canvas(int width, int height, Vector2 origin, Vector2 extent)
    {
        public byte[] Data { get; } = new byte[checked(width * height * 4)];

        public void Polygon(Vector2[] points, int color, float opacity, Func<Vector2, int>? fill = null)
        {
            Draw(points, 0, opacity, p =>
            {
                bool inside = false;
                Vector2 a = points[^1];
                foreach (Vector2 b in points)
                {
                    if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    {
                        inside = !inside;
                    }
                    a = b;
                }
                return inside ? fill?.Invoke(p) ?? color : -1;
            });
        }

        public void Stroke(Vector2[] path, float start, float end, int color, float opacity)
        {
            Draw(path, Math.Max(start, end), opacity, p =>
            {
                for (int i = 1; i < path.Length; i++)
                {
                    Vector2 q = p - path[i - 1];
                    Vector2 edge = path[i] - path[i - 1];
                    float t = Math.Clamp(Vector2.Dot(q, edge) / Math.Max(.00001f, edge.LengthSquared()), 0, 1);
                    float radius = .5f * float.Lerp(start, end, (i - 1 + t) / (path.Length - 1));
                    if ((q - t * edge).LengthSquared() <= radius * radius)
                    {
                        return color;
                    }
                }
                return -1;
            });
        }

        private void Draw(Vector2[] path, float padding, float opacity, Func<Vector2, int> shade)
        {
            if (opacity <= 0 || path.Length < 2)
            {
                return;
            }
            Vector2 step = extent / new Vector2(width, height);
            Vector2 min = (path.Aggregate(Vector2.Min) - new Vector2(padding) - origin) / step;
            Vector2 max = (path.Aggregate(Vector2.Max) + new Vector2(padding) - origin) / step;
            for (int y = Math.Max(0, (int)min.Y); y <= Math.Min(height - 1, (int)max.Y); y++)
            {
                for (int x = Math.Max(0, (int)min.X); x <= Math.Min(width - 1, (int)max.X); x++)
                {
                    int color = shade(origin + new Vector2(x + .5f, y + .5f) * step);
                    if (color < 0)
                    {
                        continue;
                    }
                    int i = 4 * (y * width + x);
                    Data[i] = (byte)(color >> 16);
                    Data[i + 1] = (byte)(color >> 8);
                    Data[i + 2] = (byte)color;
                    Data[i + 3] = (byte)(255 * opacity);
                }
            }
        }
    }
}
