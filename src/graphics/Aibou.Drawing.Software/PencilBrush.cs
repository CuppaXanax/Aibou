using System.Numerics;

namespace Aibou.Drawing.Software;

/// <summary>Graphite recipe. Width (diameter), jitter, taper length and secondary search excursion
/// are in raster pixels. Grain ranges from smooth (0) to broken paper tooth (1).</summary>
public readonly record struct PencilBrush(DrawingColor Color, float Width, float Grain = .75f,
    float Jitter = .35f, float Taper = 8, float Search = 0, bool Erase = false)
{
    /// <summary>Deposits a sampled polyline into a linear premultiplied RGBA8 image.
    /// Total polyline length may not exceed 1,000,000 pixels. Reuse a stable seed per stroke,
    /// never a playback frame. Erasure uses destination-out.</summary>
    public void Draw(SoftwareDrawingImage image, ReadOnlySpan<PencilPoint> points, int seed)
    {
        CheckImage(image);
        double length = Validate(points);
        // Noise indexes adjacent keys. Mix stroke identity first and domain-separate the search pass.
        if (Search > 0 && length > 0 && !Erase)
        {
            Pass(image, points, length, Mix((uint)seed ^ 0x9e3779b9u), true);
        }

        Pass(image, points, length, Mix((uint)seed), false);
    }

    internal static void CheckImage(SoftwareDrawingImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        image.ThrowIfDisposed();
        if (image.PixelFormat != DrawingPixelFormat.Rgba8Unorm || image.AlphaMode != DrawingAlphaMode.Premultiplied)
        {
            throw new ArgumentException("Use linear premultiplied RGBA8.", nameof(image));
        }
    }

    internal double Validate(ReadOnlySpan<PencilPoint> points)
    {
        if (Width is not (> 0 and <= 4096) || !Unit(Grain) || !Unit(Color.R) || !Unit(Color.G) ||
            !Unit(Color.B) || !Unit(Color.A) || !Distance(Taper) || !Distance(Search) || !Distance(Jitter))
        {
            throw new ArgumentException("Invalid graphite recipe.");
        }

        if (points.IsEmpty)
        {
            throw new ArgumentException("A stroke requires at least one sample.", nameof(points));
        }

        double length = 0;
        Vector2 previous = points[0].Position;
        foreach (PencilPoint point in points)
        {
            if (!Unit(point.Pressure) || !Distance(MathF.Abs(point.Position.X)) || !Distance(MathF.Abs(point.Position.Y)))
            {
                throw new ArgumentOutOfRangeException(nameof(points));
            }

            length += Vector2.Distance(previous, point.Position);
            if (length > 1_000_000)
            {
                throw new ArgumentOutOfRangeException(nameof(points), "Total stroke length exceeds 1,000,000 pixels.");
            }

            previous = point.Position;
        }

        return length;

        static bool Unit(float value) => value is >= 0 and <= 1;
        static bool Distance(float value) => value is >= 0 and <= 1_000_000;
    }

    private void Pass(SoftwareDrawingImage image, ReadOnlySpan<PencilPoint> points, double length, uint seed, bool search)
    {
        if (length == 0)
        {
            Dab(image, points[^1].Position, points[^1].Pressure, seed, 1);
            return;
        }

        // Carry spacing across sample boundaries, including stationary pen events.
        double spacing = Math.Max(.45, Width * .12);
        double count = Math.Max(2, Math.Ceiling(length / spacing));
        spacing = length / count;
        double start = 0;
        long step = 0;
        for (int i = 1; i < points.Length; i++)
        {
            PencilPoint a = points[i - 1], b = points[i];
            Vector2 delta = b.Position - a.Position;
            float segment = delta.Length();
            if (segment == 0)
            {
                continue;
            }

            Vector2 normal = new Vector2(-delta.Y, delta.X) / segment;
            double end = start + segment;
            for (; step <= count && step * spacing <= end; step++)
            {
                double s = step * spacing;
                float t = (float)((s - start) / segment);
                float pressure = float.Lerp(a.Pressure, b.Pressure, t);
                float taper = (float)Math.Min(Taper, length * .45);
                if (taper > 0)
                {
                    pressure *= MathF.Sqrt(Math.Clamp((float)Math.Min(s, length - s) / taper, 0, 1));
                }

                float offset = Jitter * Noise(seed, s / Math.Max(2, Width));
                if (search)
                {
                    offset += Search * Noise(seed ^ 0xa5a5a5a5u, s / Math.Max(25, Width * 9));
                }

                Dab(image, a.Position + delta * t + normal * offset, pressure, seed, search ? .105f : .48f);
            }

            start = end;
        }
    }

    private void Dab(SoftwareDrawingImage image, Vector2 center, float pressure, uint seed, float strength)
    {
        if (pressure <= 0)
        {
            return;
        }

        float radius = Width * (.11f + .39f * pressure);
        int left = Math.Max(0, (int)(center.X - radius - 1));
        int right = Math.Min(image.Width - 1, (int)(center.X + radius));
        int bottom = Math.Min(image.Height - 1, (int)(center.Y + radius));
        Span<byte> pixels = image.Buffer.Span;
        for (int y = Math.Max(0, (int)(center.Y - radius - 1)); y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                float distance = Vector2.Distance(center, new Vector2(x + .5f, y + .5f));
                float coverage = Math.Clamp((radius + .5f - distance) / (1 + radius * .38f), 0, 1);
                if (coverage == 0)
                {
                    continue;
                }

                // A fixed paper field interlocks overlapping strokes; pigment varies per stroke.
                uint cell = (uint)x * 0x9e3779b9u + (uint)y;
                float tooth = .65f * Random(cell) + .35f * Random(cell ^ seed);
                float pigment = Math.Clamp(2.4f * tooth + .48f * pressure - .68f, 0, 1);
                float alpha = coverage * Color.A * pressure * strength * float.Lerp(1, pigment, Grain);
                Blend(pixels.Slice(y * image.RowStrideBytes + x * 4, 4), Color, alpha, Erase);
            }
        }
    }

    internal static void Blend(Span<byte> pixel, DrawingColor color, float alpha, bool erase)
    {
        float source = erase ? 0 : 255 * alpha;
        float keep = 1 - alpha;
        pixel[0] = (byte)MathF.Round(color.R * source + pixel[0] * keep);
        pixel[1] = (byte)MathF.Round(color.G * source + pixel[1] * keep);
        pixel[2] = (byte)MathF.Round(color.B * source + pixel[2] * keep);
        pixel[3] = (byte)MathF.Round(source + pixel[3] * keep);
    }

    private static float Noise(uint seed, double x)
    {
        uint index = (uint)(long)x;
        float t = (float)(x - Math.Floor(x));
        return 2 * float.Lerp(Random(seed + index), Random(seed + index + 1), t * t * (3 - 2 * t)) - 1;
    }

    internal static float Random(uint key) => (Mix(key) >> 8) / 16777216f;

    internal static uint Mix(uint key)
    {
        key ^= key >> 16;
        key *= 0x7feb352du;
        key ^= key >> 15;
        key *= 0x846ca68bu;
        return key ^ (key >> 16);
    }
}
