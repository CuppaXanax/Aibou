namespace Aibou.Drawing.Software;

internal static class SoftwarePixelCodec
{
    public static DrawingColor Read(ReadOnlySpan<byte> source, DrawingPixelFormat format, DrawingAlphaMode alphaMode)
    {
        if (format == DrawingPixelFormat.A8Unorm)
        {
            float alphaOnly = source[0] / 255f;
            return new DrawingColor(0, 0, 0, alphaOnly);
        }
        float r, g, b, a = source[3] / 255f;
        if (format == DrawingPixelFormat.Bgra8Unorm)
        {
            b = source[0] / 255f;
            g = source[1] / 255f;
            r = source[2] / 255f;
        }
        else
        {
            r = source[0] / 255f;
            g = source[1] / 255f;
            b = source[2] / 255f;
        }
        DrawingColor color = new(r, g, b, a);
        if (alphaMode == DrawingAlphaMode.Premultiplied)
        {
            color = color.ToStraight();
        }

        if (format == DrawingPixelFormat.Rgba8UnormSrgb)
        {
            color = color.SrgbToLinear();
        }

        return color;
    }

    public static void Write(DrawingColor color, Span<byte> destination, DrawingPixelFormat format, DrawingAlphaMode alphaMode)
    {
        float a = Math.Clamp(color.A, 0, 1);
        color = new DrawingColor(Math.Clamp(color.R, 0, 1), Math.Clamp(color.G, 0, 1), Math.Clamp(color.B, 0, 1), a);
        if (format == DrawingPixelFormat.A8Unorm)
        {
            destination[0] = Byte(a);
            return;
        }
        if (format == DrawingPixelFormat.Rgba8UnormSrgb)
        {
            color = color.LinearToSrgb();
        }

        if (alphaMode == DrawingAlphaMode.Premultiplied)
        {
            color = color.ToPremultiplied();
        }

        int ri = format == DrawingPixelFormat.Bgra8Unorm ? 2 : 0;
        int bi = format == DrawingPixelFormat.Bgra8Unorm ? 0 : 2;
        destination[ri] = Byte(color.R);
        destination[1] = Byte(color.G);
        destination[bi] = Byte(color.B);
        destination[3] = Byte(a);
    }

    public static void Convert(ReadOnlySpan<byte> source, DrawingPixelFormat sourceFormat, DrawingAlphaMode sourceAlpha,
        Span<byte> destination, DrawingPixelFormat destinationFormat, DrawingAlphaMode destinationAlpha) =>
        Write(Read(source, sourceFormat, sourceAlpha), destination, destinationFormat, destinationAlpha);

    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);
}
