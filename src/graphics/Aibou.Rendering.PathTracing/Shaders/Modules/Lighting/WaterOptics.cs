using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>CPU- and GPU-callable water-surface normal and reflection approximations.</summary>
[ShaderModule("Aibou/Lighting/WaterOptics")]
internal static partial class WaterOptics
{
    private const float WaterPi = 3.14159265f;

    private static Float2 WaterAngles(Float2 localXZ, Float2 phase, float seconds) => new Float2(
        localXZ.x * 0.18f + localXZ.y * 0.12f + phase.x + seconds * 1.1f,
        localXZ.x * -0.11f + localXZ.y * 0.21f + phase.y - seconds * 0.83f);

    /// <summary>Vertical displacement in metres; WaterNormal uses its spatial derivatives.</summary>
    internal static float WaterHeight(Float2 localXZ, Float2 phase, float seconds, float strength)
    {
        Float2 angles = WaterAngles(localXZ, phase, seconds);
        return Max(strength, 0.0f) * (0.55f * Sin(angles.x) + 0.35f * Sin(angles.y));
    }

    /// <summary>Snell ray intersection with the local bed tangent plane, capped at grazing incidence.</summary>
    internal static float WaterPath(float depth, Float2 bedSlope, Float3 normal, Float3 view)
    {
        float cosine = Saturate(Dot(normal, view));
        float eta = 0.75f;
        Float3 ray = -view * eta + normal * (eta * cosine - Sqrt(1.0f - eta * eta * (1.0f - cosine * cosine)));
        return Max(depth, 0.0f) / Max(Dot(bedSlope, ray.xz) - ray.y, 0.1f);
    }

    /// <summary>Beer-Lambert bed attenuation and in-scattered deep color.</summary>
    internal static Float3 WaterTransmission(Float3 shallow, Float3 deep, float path, float extinction)
    {
        return Lerp(deep, shallow, Exp(-Max(path, 0.0f) * Max(extinction, 0.0f)));
    }

    /// <summary>Shore coverage falls smoothly to zero at the authored depth.</summary>
    internal static float WaterFoam(float depth, float limit)
    {
        float t = Saturate(1.0f - depth / Max(limit, 0.0001f));
        return limit > 0.0f ? t * t * (3.0f - 2.0f * t) : 0.0f;
    }

    /// <summary>Evaluates an analytic two-wave surface normal in local XZ space.</summary>
    /// <param name="localXZ">Position relative to the current rendering origin, in metres.</param>
    /// <param name="phase">Origin phases from <see cref="WaterOpticsPhase.FromGlobalAnchor"/>.</param>
    /// <param name="seconds">Elapsed simulation time in seconds.</param>
    /// <param name="strength">Nonnegative wave-amplitude scale.</param>
    /// <returns>A unit normal pointing toward the positive Y hemisphere.</returns>
    internal static Float3 WaterNormal(Float2 localXZ, Float2 phase, float seconds, float strength)
    {
        float amplitude = Max(strength, 0.0f);
        Float2 angles = WaterAngles(localXZ, phase, seconds);
        float waveA = angles.x;
        float waveB = angles.y;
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
        return WaterReflection(normal, view, toSun, sunRadiance, deepColor, roughness, new Float3(0.0f), false);
    }

    internal static Float3 WaterReflection(
        Float3 normal, Float3 view, Float3 toSun, Float3 sunRadiance, Float3 deepColor,
        float roughness, Float3 environment, bool useEnvironment)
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
        Float3 sky = useEnvironment ? environment : Lerp(zenith, horizon, skyBlend);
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
