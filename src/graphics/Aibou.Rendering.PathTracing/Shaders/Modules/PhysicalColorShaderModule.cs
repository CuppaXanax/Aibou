using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>Shader-side color transforms shared by the final display resolve.</summary>
[ShaderModule("Aibou/PhysicalColor")]
internal static partial class PhysicalColorShaderModule
{
    /// <summary>Decodes one component from a linear, sRGB, PQ, or HLG transfer function.</summary>
    internal static float DecodeTransfer(float value, uint transfer, float referenceWhiteNits)
    {
        if (transfer == 1u)
        {
            return value <= 0.04045f ? value / 12.92f : Pow((value + 0.055f) / 1.055f, 2.4f);
        }
        if (transfer == 2u)
        {
            return DecodePq(value) * (10000.0f / Max(referenceWhiteNits, 1e-5f));
        }
        if (transfer == 3u)
        {
            float scene = value <= 0.5f ? value * value / 3.0f
                : (Exp((value - 0.55991073f) / 0.17883277f) + 0.28466892f) / 12.0f;
            return scene * (1000.0f / Max(referenceWhiteNits, 1e-5f));
        }
        return value;
    }

    /// <summary>Converts linear RGB primaries to scene-linear Rec.709.</summary>
    /// <param name="color">Decoded linear RGB value.</param>
    /// <param name="primaries">0 Rec.709, 1 Display-P3, 2 Rec.2020, 3 ACEScg.</param>
    internal static Float3 ToRec709(Float3 color, uint primaries)
    {
        if (primaries == 1u)
        {
            return Mul(color, new Float3(1.2249401f, -0.2249404f, 0.0f),
                new Float3(-0.0420569f, 1.0420571f, 0.0f),
                new Float3(-0.0196376f, -0.0786361f, 1.0982735f));
        }
        if (primaries == 2u)
        {
            return Mul(color, new Float3(1.660491f, -0.5876411f, -0.0728499f),
                new Float3(-0.1245505f, 1.1328999f, -0.0083494f),
                new Float3(-0.0181508f, -0.1005789f, 1.1187297f));
        }
        if (primaries == 3u)
        {
            return Mul(color, new Float3(1.7050515f, -0.6217907f, -0.0832584f),
                new Float3(-0.1302571f, 1.1408028f, -0.0105485f),
                new Float3(-0.0240033f, -0.1289688f, 1.1529721f));
        }
        return color;
    }

    /// <summary>Applies manual exposure and linear white-balance gains.</summary>
    internal static Float3 ApplyExposureWhiteBalance(Float3 sceneLinear, float exposure, Float3 whiteBalance) =>
        sceneLinear * exposure * whiteBalance;

    /// <summary>Computes the neighborhood-adaptive exposure gain from mean log luminance.</summary>
    internal static float LocalExposureGain(float averageLogLuminance, float strength) =>
        Pow(0.18f / Max(Exp2(averageLogLuminance), 1e-6f), Saturate(strength));

    /// <summary>Applies a selected SDR display tone curve to scene-linear Rec.709.</summary>
    /// <param name="color">Exposed and graded scene-linear Rec.709 value.</param>
    /// <param name="transform">0 ACES, 1 AgX, 2 Reinhard, 3 linear clamp.</param>
    internal static Float3 ApplyDisplayTransform(Float3 color, uint transform)
    {
        if (transform == 1u)
        {
            return AgX(color);
        }
        if (transform == 2u)
        {
            color = Max(color, 0.0f);
            return color / (1.0f + color);
        }
        if (transform == 3u)
        {
            return Saturate(color);
        }
        return Aces(color);
    }

    /// <summary>Applies per-channel lift, gain, and gamma controls in linear light.</summary>
    internal static Float3 ApplyLiftGammaGain(Float3 color, Float3 lift, Float3 gamma, Float3 gain)
    {
        color = Max((color + lift) * gain, 0.0f);
        return new Float3(
            Pow(color.x, 1.0f / Max(gamma.x, 1e-5f)),
            Pow(color.y, 1.0f / Max(gamma.y, 1e-5f)),
            Pow(color.z, 1.0f / Max(gamma.z, 1e-5f)));
    }

    /// <summary>Applies an RGB channel mixer to linear-light color.</summary>
    internal static Float3 ApplyRgbMixer(Float3 color, Float3 red, Float3 green, Float3 blue) =>
        new Float3(Dot(color, red), Dot(color, green), Dot(color, blue));

    /// <summary>Applies a bounded luminance false-color ramp.</summary>
    internal static Float3 FalseColor(Float3 color, float minimumEv, float maximumEv)
    {
        float luminance = Dot(Max(color, 0.0f), new Float3(0.2126f, 0.7152f, 0.0722f));
        float ev = Log2(Max(luminance, 1e-10f));
        if (ev < minimumEv)
        {
            return new Float3(0.0f, 0.0f, 0.25f);
        }
        if (ev > maximumEv)
        {
            return new Float3(1.0f, 1.0f, 1.0f);
        }
        float value = Saturate((ev - minimumEv) / Max(maximumEv - minimumEv, 1e-5f));
        Float3 low = new Float3(0.0f, 0.05f, 1.0f);
        Float3 middle = new Float3(0.0f, 1.0f, 0.1f);
        Float3 high = new Float3(1.0f, 0.05f, 0.0f);
        return value < 0.5f ? Lerp(low, middle, value * 2.0f)
            : Lerp(middle, high, (value - 0.5f) * 2.0f);
    }

    /// <summary>Encodes linear Rec.709 display values as sRGB, HDR10 PQ, or scRGB.</summary>
    /// <param name="displayLinear">Tone-mapped Rec.709 light.</param>
    /// <param name="outputMode">0 sRGB, 1 HDR10/PQ, 2 scRGB.</param>
    /// <param name="paperWhiteNits">Calibrated display reference white.</param>
    /// <param name="peakLuminanceNits">Calibrated peak display luminance.</param>
    internal static Float3 EncodeDisplayOutput(Float3 displayLinear, uint outputMode,
        float paperWhiteNits, float peakLuminanceNits)
    {
        if (outputMode == 2u)
        {
            Float3 nits = MapToPeak(displayLinear, paperWhiteNits, peakLuminanceNits);
            return nits / 80.0f;
        }
        if (outputMode == 1u)
        {
            Float3 nits = MapToPeak(displayLinear, paperWhiteNits, peakLuminanceNits);
            Float3 rec2020 = Mul(nits, new Float3(0.627404f, 0.329283f, 0.0433136f),
                new Float3(0.069097f, 0.919540f, 0.0113612f),
                new Float3(0.0163916f, 0.0880132f, 0.895595f));
            return new Float3(EncodePq(rec2020.x / 10000.0f),
                EncodePq(rec2020.y / 10000.0f), EncodePq(rec2020.z / 10000.0f));
        }
        return LinearToSrgb(displayLinear);
    }

    private static Float3 MapToPeak(Float3 color, float paperWhite, float peakNits)
    {
        float range = Max(peakNits / Max(paperWhite, 1e-5f), 1.0f);
        float knee = Min(1.0f, range * 0.75f);
        float shoulder = Max(range - knee, 1e-5f);
        return new Float3(MapToPeak(color.x, knee, shoulder), MapToPeak(color.y, knee, shoulder),
            MapToPeak(color.z, knee, shoulder)) * paperWhite;
    }

    private static float MapToPeak(float value, float knee, float shoulder) =>
        value <= knee ? Max(value, 0.0f) : knee + shoulder * (1.0f - Exp(-(value - knee) / shoulder));

    private static Float3 Aces(Float3 color)
    {
        color = Max(color, 0.0f);
        return Saturate((color * (2.51f * color + 0.03f)) / (color * (2.43f * color + 0.59f) + 0.14f));
    }

    private static Float3 AgX(Float3 color)
    {
        const float minEv = -12.47393f;
        const float maxEv = 4.026069f;
        Float3 c = Mul(Max(color, 0.0f), new Float3(0.84247906f, 0.04232824f, 0.042375654f),
            new Float3(0.0784336f, 0.87846863f, 0.0784336f),
            new Float3(0.079223745f, 0.07916613f, 0.87914294f));
        c = Clamp(Log2(Max(c, 1e-10f)), minEv, maxEv);
        c = (c - minEv) / (maxEv - minEv);
        c = AgXContrast(c);
        c = Mul(c, new Float3(1.196879f, -0.05289685f, -0.052971635f),
            new Float3(-0.09802088f, 1.1519032f, -0.09804345f),
            new Float3(-0.09902974f, -0.09896118f, 1.1510737f));
        return Saturate(Pow(Max(c, 0.0f), 2.2f));
    }

    private static Float3 AgXContrast(Float3 x)
    {
        Float3 x2 = x * x;
        Float3 x4 = x2 * x2;
        return 15.5f * x4 * x2 - 40.14f * x4 * x + 31.96f * x4 -
            6.868f * x2 * x + 0.4298f * x2 + 0.1191f * x - 0.00232f;
    }

    private static Float3 LinearToSrgb(Float3 color)
    {
        color = Saturate(color);
        Float3 low = color * 12.92f;
        Float3 high = 1.055f * Pow(color, 1.0f / 2.4f) - 0.055f;
        return new Float3(color.x <= 0.0031308f ? low.x : high.x,
            color.y <= 0.0031308f ? low.y : high.y,
            color.z <= 0.0031308f ? low.z : high.z);
    }

    private static float DecodePq(float value)
    {
        const float m1 = 2610.0f / 16384.0f;
        const float m2 = 2523.0f / 32.0f;
        const float c1 = 3424.0f / 4096.0f;
        const float c2 = 2413.0f / 128.0f;
        const float c3 = 2392.0f / 128.0f;
        float p = Pow(Saturate(value), 1.0f / m2);
        return Pow(Max(p - c1, 0.0f) / Max(c2 - c3 * p, 1e-8f), 1.0f / m1);
    }

    private static float EncodePq(float normalizedNits)
    {
        const float m1 = 2610.0f / 16384.0f;
        const float m2 = 2523.0f / 32.0f;
        const float c1 = 3424.0f / 4096.0f;
        const float c2 = 2413.0f / 128.0f;
        const float c3 = 2392.0f / 128.0f;
        float p = Pow(Saturate(normalizedNits), m1);
        return Pow((c1 + c2 * p) / (1.0f + c3 * p), m2);
    }

    private static Float3 Mul(Float3 v, Float3 row0, Float3 row1, Float3 row2) =>
        new Float3(Dot(v, row0), Dot(v, row1), Dot(v, row2));
}
