using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules;

/// <summary>
/// CPU-callable energy-aware Lambert and GGX path-tracing BSDF helpers.
/// </summary>
[ShaderModule("Aibou/PathBsdf")]
internal static partial class PathBsdf
{
    private const float Pi = 3.14159265f;
    private const float InvPi = 0.318309886f;

    /// <summary>
    /// Evaluates the BRDF and the solid-angle PDF of its diffuse/GGX sampling mixture.
    /// </summary>
    /// <returns>BRDF in xyz (without the cosine factor) and the mixture PDF in w.</returns>
    public static Float4 Evaluate(
        Float3 n,
        Float3 v,
        Float3 l,
        Float3 color,
        float metallic,
        float roughness)
    {
        n = NormalizeOrZero(n);
        v = NormalizeOrZero(v);
        l = NormalizeOrZero(l);
        float nDotV = Dot(n, v);
        float nDotL = Dot(n, l);
        if (nDotV <= 0.0f || nDotL <= 0.0f)
        {
            return new Float4(0.0f);
        }

        Float3 halfSum = v + l;
        if (Dot(halfSum, halfSum) <= 1e-8f)
        {
            return new Float4(0.0f);
        }

        Float3 h = Normalize(halfSum);
        float nDotH = Saturate(Dot(n, h));
        float vDotH = Saturate(Dot(v, h));
        float m = Saturate(metallic);
        float r = Clamp(roughness, 0.1f, 1.0f);
        Float3 baseColor = Clamp(color, new Float3(0.0f), new Float3(1.0f));
        Float3 f0 = Lerp(new Float3(0.04f), baseColor, m);
        Float3 fresnel = f0 + (new Float3(1.0f) - f0) * Pow(1.0f - vDotH, 5.0f);

        float alpha = r * r;
        float alphaSquared = alpha * alpha;
        float distributionDenominator = nDotH * nDotH * (alphaSquared - 1.0f) + 1.0f;
        float distribution = alphaSquared / (Pi * distributionDenominator * distributionDenominator);
        float geometryV = SmithGgx(nDotV, alphaSquared);
        float geometryL = SmithGgx(nDotL, alphaSquared);
        Float3 specular = fresnel * (distribution * geometryV * geometryL / (4.0f * nDotV * nDotL));
        Float3 diffuse = baseColor * (new Float3(1.0f) - fresnel) * ((1.0f - m) * InvPi);
        float pdf = MixturePdf(nDotL, nDotH, vDotH, baseColor, m, r);
        Float3 brdf = diffuse + specular;
        return new Float4(brdf.x, brdf.y, brdf.z, pdf);
    }

    /// <summary>
    /// Samples the diffuse/GGX mixture using two uniform random values.
    /// </summary>
    /// <returns>A unit outgoing direction above the surface, or zero when the GGX sample reflects below it.</returns>
    public static Float3 Sample(
        Float3 n,
        Float3 v,
        Float3 color,
        float metallic,
        float roughness,
        float select,
        float u,
        float w)
    {
        n = NormalizeOrZero(n);
        v = NormalizeOrZero(v);
        if (Dot(n, n) <= 0.0f || Dot(n, v) <= 0.0f)
        {
            return new Float3(0.0f);
        }

        float m = Saturate(metallic);
        float r = Clamp(roughness, 0.1f, 1.0f);
        Float3 baseColor = Clamp(color, new Float3(0.0f), new Float3(1.0f));
        float diffuseProbability = DiffuseProbability(baseColor, m);
        float sampleU = Clamp(u, 0.0f, 1.0f);
        float sampleW = Clamp(w, 0.0f, 1.0f);
        Float3 tangent;
        Float3 bitangent;
        BuildBasis(n, out tangent, out bitangent);

        if (select < diffuseProbability)
        {
            float radius = Sqrt(sampleU);
            float phi = 2.0f * Pi * sampleW;
            float x = radius * Cos(phi);
            float y = radius * Sin(phi);
            float z = Sqrt(Max(1.0f - sampleU, 0.0f));
            return Normalize(n * z + tangent * x + bitangent * y);
        }

        float alpha = r * r;
        float alphaSquared = alpha * alpha;
        float cosTheta = Sqrt((1.0f - sampleU) / (1.0f + (alphaSquared - 1.0f) * sampleU));
        float sinTheta = Sqrt(Max(1.0f - cosTheta * cosTheta, 0.0f));
        float specularPhi = 2.0f * Pi * sampleW;
        Float3 halfVector = Normalize(
            tangent * (sinTheta * Cos(specularPhi)) +
            bitangent * (sinTheta * Sin(specularPhi)) +
            n * cosTheta);
        if (Dot(v, halfVector) <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 outgoing = Normalize(Reflect(-v, halfVector));
        return Dot(n, outgoing) > 0.0f ? outgoing : new Float3(0.0f);
    }

    private static float MixturePdf(
        float nDotL,
        float nDotH,
        float vDotH,
        Float3 color,
        float metallic,
        float roughness)
    {
        float diffuseProbability = DiffuseProbability(color, metallic);
        float diffusePdf = nDotL * InvPi;
        float alpha = roughness * roughness;
        float alphaSquared = alpha * alpha;
        float denominator = nDotH * nDotH * (alphaSquared - 1.0f) + 1.0f;
        float distribution = alphaSquared / (Pi * denominator * denominator);
        float specularPdf = vDotH > 0.0f
            ? distribution * nDotH / (4.0f * vDotH)
            : 0.0f;
        return diffuseProbability * diffusePdf + (1.0f - diffuseProbability) * specularPdf;
    }

    private static float DiffuseProbability(Float3 color, float metallic)
    {
        Float3 f0 = Lerp(new Float3(0.04f), color, metallic);
        float f0Luminance = Luminance(f0);
        float diffuseEnergy = Luminance(color) * (1.0f - metallic) * (1.0f - f0Luminance);
        float specularEnergy = f0Luminance;
        float totalEnergy = diffuseEnergy + specularEnergy;
        return totalEnergy > 1e-6f ? diffuseEnergy / totalEnergy : 1.0f;
    }

    private static float Luminance(Float3 value) =>
        Max(0.2126f * value.x + 0.7152f * value.y + 0.0722f * value.z, 0.0f);

    private static float SmithGgx(float nDotDirection, float alphaSquared)
    {
        float nDotDirectionSquared = nDotDirection * nDotDirection;
        float root = Sqrt(alphaSquared + (1.0f - alphaSquared) * nDotDirectionSquared);
        return 2.0f * nDotDirection / (nDotDirection + root);
    }

    private static Float3 NormalizeOrZero(Float3 value)
    {
        float lengthSquared = Dot(value, value);
        return lengthSquared > 1e-8f ? value * Rsqrt(lengthSquared) : new Float3(0.0f);
    }

    private static void BuildBasis(Float3 n, out Float3 tangent, out Float3 bitangent)
    {
        Float3 helper = Abs(n.z) < 0.999f
            ? new Float3(0.0f, 0.0f, 1.0f)
            : new Float3(0.0f, 1.0f, 0.0f);
        tangent = Normalize(Cross(helper, n));
        bitangent = Cross(n, tangent);
    }
}
