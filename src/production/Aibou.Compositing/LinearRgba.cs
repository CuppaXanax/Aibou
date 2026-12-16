namespace Aibou.Compositing;

/// <summary>A linear-light, premultiplied RGBA pixel.</summary>
public readonly record struct LinearRgba(float R, float G, float B, float A)
{
    /// <summary>Transparent black.</summary>
    public static LinearRgba Transparent => default;

    /// <summary>Converts a straight-alpha linear color to premultiplied form.</summary>
    public static LinearRgba FromStraight(float r, float g, float b, float a)
    {
        float alpha = Math.Clamp(a, 0, 1);
        return new LinearRgba(r * alpha, g * alpha, b * alpha, alpha);
    }

    internal LinearRgba Scale(float factor) => new(R * factor, G * factor, B * factor, A * factor);

    internal static LinearRgba Over(LinearRgba source, LinearRgba destination)
    {
        float inverse = 1 - source.A;
        return new LinearRgba(
            source.R + destination.R * inverse,
            source.G + destination.G * inverse,
            source.B + destination.B * inverse,
            source.A + destination.A * inverse);
    }
}
