using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>CPU- and GPU-callable water-surface normal and reflection approximations.</summary>
[ShaderModule("Aibou/Lighting/WaterOptics")]
internal static partial class WaterOptics
{
    private const float WaterPi = 3.14159265f;

    /// <summary>Evaluates an analytic two-wave surface normal in local XZ space.</summary>
    /// <param name="localXZ">Position relative to the current rendering origin, in metres.</param>
    /// <param name="phase">Origin phases from <see cref="WaterOpticsPhase.FromGlobalAnchor"/>.</param>
    /// <param name="seconds">Elapsed simulation time in seconds.</param>
    /// <param name="strength">Nonnegative wave-amplitude scale.</param>
    /// <returns>A unit normal pointing toward the positive Y hemisphere.</returns>
    internal static Float3 WaterNormal(Float2 localXZ, Float2 phase, float seconds, float strength)
    {
        float amplitude = Max(strength, 0.0f);
        float waveA = localXZ.x * 0.18f + localXZ.y * 0.12f + phase.x + seconds * 1.1f;
        float waveB = localXZ.x * -0.11f + localXZ.y * 0.21f + phase.y - seconds * 0.83f;
        float slopeX = amplitude * (0.55f * Cos(waveA) * 0.18f - 0.35f * Cos(waveB) * 0.11f);
        float slopeZ = amplitude * (0.55f * Cos(waveA) * 0.12f + 0.35f * Cos(waveB) * 0.21f);
        Float3 unnormalized = new Float3(-slopeX, 1.0f, -slopeZ);
        float lengthSquared = Dot(unnormalized, unnormalized);
        return lengthSquared > 1e-8f ? unnormalized / Sqrt(lengthSquared) : new Float3(0.0f, 1.0f, 0.0f);
    }

    /// <summary>Approximates water reflection with dielectric Fresnel, a sky gradient, and a rough sun glint.</summary>
    /// <param name="normal">The water-surface normal.</param>
    /// <param name="view">Direction from the surface toward the viewer.</param>
    /// <param name="toSun">Direction from the surface toward the sun.</param>
    /// <param name="sunRadiance">Incident solar radiance.</param>
    /// <param name="deepColor">The water color beneath the surface.</param>
    /// <param name="roughness">Perceptual surface roughness in [0, 1].</param>
    /// <returns>Approximate reflected and subsurface water radiance.</returns>
    internal static Float3 WaterResponse(
        Float3 normal,
        Float3 view,
        Float3 toSun,
        Float3 sunRadiance,
        Float3 deepColor,
        float roughness)
    {
        Float3 n = WaterNormalize(normal, new Float3(0.0f, 1.0f, 0.0f));
        Float3 v = WaterNormalize(view, new Float3(0.0f, 1.0f, 0.0f));
        Float3 l = WaterNormalize(toSun, new Float3(0.0f, 1.0f, 0.0f));
        bool underwater = v.y < 0.0f;
        if (Dot(n, v) < 0.0f)
        {
            n = -n;
        }

        float nDotV = Saturate(Dot(n, v));
        float fresnel = 0.02f + 0.98f * Pow(1.0f - nDotV, 5.0f);
        Float3 reflected = Reflect(-v, n);
        Float3 zenith = new Float3(0.12f, 0.30f, 0.52f);
        Float3 horizon = new Float3(0.48f, 0.62f, 0.72f);
        float skyBlend = Saturate(1.0f - Max(reflected.y, 0.0f));
        Float3 sky = Lerp(zenith, horizon, skyBlend);
        if (underwater)
        {
            sky = deepColor;
        }

        float r = Clamp(roughness, 0.04f, 1.0f);
        float alpha = r * r;
        float alphaSquared = alpha * alpha;
        float nDotL = Saturate(Dot(n, l));
        Float3 halfSum = v + l;
        float halfLengthSquared = Dot(halfSum, halfSum);
        Float3 h = halfLengthSquared > 1e-8f ? halfSum / Sqrt(halfLengthSquared) : n;
        float nDotH = Saturate(Dot(n, h));
        float vDotH = Saturate(Dot(v, h));
        float distributionDenominator = nDotH * nDotH * (alphaSquared - 1.0f) + 1.0f;
        float distribution = alphaSquared / Max(WaterPi * distributionDenominator * distributionDenominator, 1e-6f);
        float geometryK = (r + 1.0f) * (r + 1.0f) / 8.0f;
        float geometryV = nDotV / Max(nDotV * (1.0f - geometryK) + geometryK, 1e-6f);
        float geometryL = nDotL / Max(nDotL * (1.0f - geometryK) + geometryK, 1e-6f);
        float specularScale = nDotL > 0.0f
            ? distribution * geometryV * geometryL / Max(4.0f * nDotV * nDotL, 1e-5f) * nDotL
            : 0.0f;
        Float3 sunFresnel = new Float3(0.02f + 0.98f * Pow(1.0f - vDotH, 5.0f));
        Float3 sunGlint = sunRadiance * sunFresnel * specularScale;
        return deepColor * (1.0f - fresnel) + sky * fresnel + sunGlint;
    }

    private static Float3 WaterNormalize(Float3 value, Float3 fallback)
    {
        float lengthSquared = Dot(value, value);
        return lengthSquared > 1e-8f ? value / Sqrt(lengthSquared) : fallback;
    }
}
