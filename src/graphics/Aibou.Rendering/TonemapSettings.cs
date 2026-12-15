using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Controls the parametric filmic curve and its display-space grading.</summary>
public struct TonemapSettings : IEquatable<TonemapSettings>
{
    /// <summary>Filmic curve slope.</summary>
    public float Slope;
    /// <summary>Filmic toe strength.</summary>
    public float Toe;
    /// <summary>Filmic shoulder strength.</summary>
    public float Shoulder;
    /// <summary>Black clipping threshold.</summary>
    public float BlackClip;
    /// <summary>White clipping threshold.</summary>
    public float WhiteClip;
    /// <summary>Post-tonemap saturation multiplier.</summary>
    public float Saturation;
    /// <summary>Post-tonemap contrast multiplier.</summary>
    public float Contrast;
    /// <summary>Post-tonemap RGB tint.</summary>
    public Vector3 Tint;

    /// <summary>Initializes settings to the neutral parametric filmic defaults.</summary>
    public TonemapSettings()
    {
        Slope = 0.88f;
        Toe = 0.55f;
        Shoulder = 0.26f;
        BlackClip = 0f;
        WhiteClip = 0.04f;
        Saturation = 1f;
        Contrast = 1f;
        Tint = Vector3.One;
    }

    /// <summary>Gets the neutral parametric filmic settings.</summary>
    public static TonemapSettings Default => new();

    /// <summary>Linearly interpolates all settings.</summary>
    public static TonemapSettings Lerp(in TonemapSettings a, in TonemapSettings b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new TonemapSettings
        {
            Slope = float.Lerp(a.Slope, b.Slope, t),
            Toe = float.Lerp(a.Toe, b.Toe, t),
            Shoulder = float.Lerp(a.Shoulder, b.Shoulder, t),
            BlackClip = float.Lerp(a.BlackClip, b.BlackClip, t),
            WhiteClip = float.Lerp(a.WhiteClip, b.WhiteClip, t),
            Saturation = float.Lerp(a.Saturation, b.Saturation, t),
            Contrast = float.Lerp(a.Contrast, b.Contrast, t),
            Tint = Vector3.Lerp(a.Tint, b.Tint, t)
        };
    }

    /// <inheritdoc />
    public readonly bool Equals(TonemapSettings other) =>
        Slope.Equals(other.Slope) && Toe.Equals(other.Toe) && Shoulder.Equals(other.Shoulder) &&
        BlackClip.Equals(other.BlackClip) && WhiteClip.Equals(other.WhiteClip) &&
        Saturation.Equals(other.Saturation) && Contrast.Equals(other.Contrast) && Tint.Equals(other.Tint);

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is TonemapSettings other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() =>
        HashCode.Combine(Slope, Toe, Shoulder, BlackClip, WhiteClip, Saturation, Contrast, Tint);

    /// <summary>Tests settings for equality.</summary>
    public static bool operator ==(TonemapSettings left, TonemapSettings right) => left.Equals(right);
    /// <summary>Tests settings for inequality.</summary>
    public static bool operator !=(TonemapSettings left, TonemapSettings right) => !left.Equals(right);
}
