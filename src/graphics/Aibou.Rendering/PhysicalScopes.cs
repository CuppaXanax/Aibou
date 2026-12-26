using System.Numerics;

namespace Aibou.Rendering;

/// <summary>CPU scopes and false-color diagnostics for offline review and editor monitoring.</summary>
public static class PhysicalScopes
{
    /// <summary>Returns the log2-luminance range represented by the scope bins.</summary>
    public const float MinimumLog2Luminance = -16f;
    /// <inheritdoc cref="MinimumLog2Luminance"/>
    public const float MaximumLog2Luminance = 16f;

    /// <summary>Builds a deterministic log2-luminance histogram from linear Rec.709 half-float RGBA.</summary>
    public static int BuildLuminanceHistogram(ReadOnlySpan<Half> rgba, Span<int> bins)
    {
        if ((rgba.Length & 3) != 0)
        {
            throw new ArgumentException("Scope input must contain complete RGBA pixels.", nameof(rgba));
        }
        if (bins.Length == 0)
        {
            throw new ArgumentException("At least one histogram bin is required.", nameof(bins));
        }
        bins.Clear();
        int sampled = 0;
        float scale = bins.Length / (MaximumLog2Luminance - MinimumLog2Luminance);
        for (int i = 0; i < rgba.Length; i += 4)
        {
            float alpha = (float)rgba[i + 3];
            float red = (float)rgba[i];
            float green = (float)rgba[i + 1];
            float blue = (float)rgba[i + 2];
            if (!float.IsFinite(alpha) || alpha <= 0f || !float.IsFinite(red) ||
                !float.IsFinite(green) || !float.IsFinite(blue))
            {
                continue;
            }
            float luminance = MathF.Max(0f, MathF.Max(red, 0f) * 0.2126f +
                MathF.Max(green, 0f) * 0.7152f + MathF.Max(blue, 0f) * 0.0722f);
            if (luminance <= 0f)
            {
                continue;
            }
            float log = MathF.Log2(luminance);
            int index = (int)((log - MinimumLog2Luminance) * scale);
            bins[Math.Clamp(index, 0, bins.Length - 1)]++;
            sampled++;
        }
        return sampled;
    }

    /// <summary>Builds a per-column luminance waveform in a caller-owned column-major grid.</summary>
    public static void BuildLuminanceWaveform(ReadOnlySpan<Half> rgba, int width, int height,
        Span<int> waveform, int levels = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        int pixels = checked(width * height);
        if (rgba.Length != checked(pixels * 4) || waveform.Length != checked(width * levels))
        {
            throw new ArgumentException("Waveform and image dimensions do not match.");
        }
        waveform.Clear();
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 4;
                float alpha = (float)rgba[offset + 3];
                float r = (float)rgba[offset];
                float g = (float)rgba[offset + 1];
                float b = (float)rgba[offset + 2];
                if (!float.IsFinite(alpha) || alpha <= 0f ||
                    !float.IsFinite(r) || !float.IsFinite(g) || !float.IsFinite(b))
                {
                    continue;
                }
                float luminance = MathF.Max(0f, r * 0.2126f + g * 0.7152f + b * 0.0722f);
                int level = Math.Clamp((int)(MathF.Log2(MathF.Max(luminance, 1e-8f) /
                    MathF.Pow(2f, MinimumLog2Luminance)) /
                    (MaximumLog2Luminance - MinimumLog2Luminance) * levels), 0, levels - 1);
                waveform[x * levels + level]++;
            }
        }
    }

    /// <summary>Maps linear Rec.709 luminance to blue/green/red false color in [0,1].</summary>
    public static Vector3 FalseColor(Vector3 linearRgb, float minimumEv = -8f, float maximumEv = 8f)
    {
        if (!float.IsFinite(minimumEv) || !float.IsFinite(maximumEv) || maximumEv <= minimumEv)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumEv));
        }
        float luminance = MathF.Max(0f, Vector3.Dot(Vector3.Max(linearRgb, Vector3.Zero),
            new Vector3(0.2126f, 0.7152f, 0.0722f)));
        float ev = MathF.Log2(MathF.Max(luminance, 1e-10f));
        if (ev < minimumEv)
        {
            return new Vector3(0f, 0f, 0.25f);
        }
        if (ev > maximumEv)
        {
            return Vector3.One;
        }
        float t = (ev - minimumEv) / (maximumEv - minimumEv);
        Vector3 low = new(0f, 0.05f, 1f);
        Vector3 mid = new(0f, 1f, 0.1f);
        Vector3 high = new(1f, 0.05f, 0f);
        return t < 0.5f ? Vector3.Lerp(low, mid, t * 2f) : Vector3.Lerp(mid, high, (t - 0.5f) * 2f);
    }
}
