using System.Numerics;

namespace Aibou.Drawing;

/// <summary>A linear-light, straight-alpha color with packed RGBA8 conversion helpers.</summary>
public readonly struct DrawingColor(float r, float g, float b, float a = 1f) : IEquatable<DrawingColor>
{
    /// <summary>Gets the red channel.</summary>
    public readonly float R = r;
    /// <summary>Gets the green channel.</summary>
    public readonly float G = g;
    /// <summary>Gets the blue channel.</summary>
    public readonly float B = b;
    /// <summary>Gets the alpha channel.</summary>
    public readonly float A = a;
    /// <summary>Fully transparent black.</summary>
    public static DrawingColor Transparent => new(0, 0, 0, 0);
    /// <summary>Opaque black.</summary>
    public static DrawingColor Black => new(0, 0, 0);
    /// <summary>Opaque white.</summary>
    public static DrawingColor White => new(1, 1, 1);
    /// <summary>Opaque red.</summary>
    public static DrawingColor Red => new(1, 0, 0);
    /// <summary>Opaque green.</summary>
    public static DrawingColor Green => new(0, 1, 0);
    /// <summary>Opaque blue.</summary>
    public static DrawingColor Blue => new(0, 0, 1);
    /// <summary>Opaque cornflower blue.</summary>
    public static DrawingColor CornflowerBlue => FromRgba8Straight(0x6495EDFFu).SrgbToLinear();

    /// <summary>Returns the color with RGB multiplied by alpha.</summary>
    public DrawingColor ToPremultiplied() => new(R * A, G * A, B * A, A);
    /// <summary>Returns the color with RGB divided by alpha, or black when alpha is zero.</summary>
    public DrawingColor ToStraight() => A == 0 ? new(0, 0, 0, 0) : new(R / A, G / A, B / A, A);
    /// <summary>Decodes the RGB channels from sRGB to linear light.</summary>
    public DrawingColor SrgbToLinear() => new(SrgbToLinear(R), SrgbToLinear(G), SrgbToLinear(B), A);
    /// <summary>Encodes the linear RGB channels as sRGB.</summary>
    public DrawingColor LinearToSrgb() => new(LinearToSrgb(R), LinearToSrgb(G), LinearToSrgb(B), A);
    /// <summary>Converts an sRGB channel to linear light.</summary>
    public static float SrgbToLinear(float value) => value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);
    /// <summary>Converts a linear-light channel to sRGB.</summary>
    public static float LinearToSrgb(float value) => value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow(value, 1f / 2.4f) - 0.055f;
    /// <summary>Packs this color as R,G,B,A bytes, premultiplying RGB first.</summary>
    public uint ToRgba8Premultiplied() => Pack(ToPremultiplied());
    /// <summary>Packs this color as R,G,B,A bytes without changing alpha mode.</summary>
    public uint ToRgba8Straight() => Pack(this);
    /// <summary>Creates a straight-alpha color from packed R,G,B,A bytes.</summary>
    public static DrawingColor FromRgba8Straight(uint rgba) => Unpack(rgba);
    /// <summary>Creates a color from packed premultiplied R,G,B,A bytes.</summary>
    public static DrawingColor FromRgba8Premultiplied(uint rgba) => Unpack(rgba).ToStraight();
    /// <summary>Creates a color from packed premultiplied B,G,R,A bytes.</summary>
    public static DrawingColor FromBgra8Premultiplied(uint bgra)
    {
        DrawingColor value = Unpack(bgra);
        return new DrawingColor(value.B, value.G, value.R, value.A).ToStraight();
    }

    /// <inheritdoc />
    public bool Equals(DrawingColor other) => R.Equals(other.R) && G.Equals(other.G) && B.Equals(other.B) && A.Equals(other.A);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DrawingColor other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(R, G, B, A);
    /// <summary>Compares two colors for equality.</summary>
    public static bool operator ==(DrawingColor left, DrawingColor right) => left.Equals(right);
    /// <summary>Compares two colors for inequality.</summary>
    public static bool operator !=(DrawingColor left, DrawingColor right) => !left.Equals(right);

    private static uint Pack(DrawingColor c) => ((uint)Byte(c.R) << 24) | ((uint)Byte(c.G) << 16) | ((uint)Byte(c.B) << 8) | Byte(c.A);
    private static byte Byte(float value) => (byte)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);
    private static DrawingColor Unpack(uint value) => new(((value >> 24) & 255) / 255f, ((value >> 16) & 255) / 255f, ((value >> 8) & 255) / 255f, (value & 255) / 255f);
}
