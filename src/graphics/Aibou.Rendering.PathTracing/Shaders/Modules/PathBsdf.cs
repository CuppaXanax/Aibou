using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.CharacterLobes;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.PrincipledLobes;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules;

/// <summary>
/// CPU-callable energy-aware Lambert, GGX, and character surface path-tracing BSDF helpers.
/// </summary>
[ShaderModule("Aibou/PathBsdf")]
internal static partial class PathBsdf
{
    private const float Pi = 3.14159265f;
    private const float InvPi = 0.318309886f;
    private const float InvByteMax = 0.00392156886f;
    private const uint ByteMask = 0xFFu;
    private const uint KindMask = 0xFu;
    private const uint KindFabric = 2u;
    private const uint KindSkin = 6u;
    private const uint KindEyeCornea = 7u;
    private const uint KindHairFiber = 8u;
    private const uint KindLayered = 11u;

    /// <summary>Importance mixture retains reflection support even for fully transmitting sheets.</summary>
    internal static float SheetProbability(Float4 packedCharacter, float metallic)
    {
        uint header = AsUInt(packedCharacter.x);
        uint kind = header & KindMask;
        float weight = (float)((header >> 4) & ByteMask) * InvByteMax;
        if (kind == 4u)
        {
            return weight * 0.75f;
        }
        if (kind == KindLayered)
        {
            float transmission = (float)(AsUInt(packedCharacter.y) >> 24) * InvByteMax;
            return weight * transmission * (1.0f - Saturate(metallic)) * 0.75f;
        }
        return 0.0f;
    }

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
        float r = Clamp(roughness, 0.04f, 1.0f);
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
        float r = Clamp(roughness, 0.04f, 1.0f);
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

    /// <summary>
    /// Evaluates either the standard path-tracing BSDF or a packed character surface response while preserving
    /// exact PDF consistency with <see cref="SampleCharacter"/>.
    /// </summary>
    public static Float4 EvaluateCharacter(
        Float3 n,
        Float3 v,
        Float3 l,
        Float3 color,
        float metallic,
        float roughness,
        Float4 packedCharacter)
    {
        uint header = AsUInt(packedCharacter.x);
        uint kind = header & KindMask;
        float blendWeight = (float)((header >> 4) & ByteMask) * InvByteMax;
        float samplingRoughness = CharacterSamplingRoughness(roughness, header, kind, blendWeight);
        Float4 baseEval = Evaluate(n, v, l, color, metallic, samplingRoughness);
        float sheetProbability = SheetProbability(packedCharacter, metallic);
        if (header == 0u || kind == 0u || blendWeight <= 0.0f || (baseEval.w <= 0.0f && sheetProbability <= 0.0f))
        {
            return baseEval;
        }

        Float3 nn = NormalizeOrZero(n);
        Float3 vv = NormalizeOrZero(v);
        Float3 ll = NormalizeOrZero(l);
        float cosine = Dot(nn, ll);
        if (Dot(nn, vv) <= 0.0f || Abs(cosine) <= 1e-7f)
        {
            return new Float4(0.0f);
        }
        float nDotL = Abs(cosine);
        Float3 baseResponse = baseEval.xyz * nDotL;

        float primaryRoughness = (float)((header >> 12) & ByteMask) * InvByteMax;
        float secondaryRoughness = (float)((header >> 20) & ByteMask) * InvByteMax;

        uint scatterBits = AsUInt(packedCharacter.y);
        Float3 scatterColor = new Float3(
            (float)(scatterBits & ByteMask) * InvByteMax,
            (float)((scatterBits >> 8) & ByteMask) * InvByteMax,
            (float)((scatterBits >> 16) & ByteMask) * InvByteMax);
        float subsurfaceStrength = (float)((scatterBits >> 24) & ByteMask) * InvByteMax * 2.0f;

        uint lobeBits = AsUInt(packedCharacter.z);
        float secondaryLobeWeight = (float)(lobeBits & ByteMask) * InvByteMax;
        float transmissionStrength = (float)((lobeBits >> 8) & ByteMask) * InvByteMax * 2.0f;
        float selfShadowStrength = (float)((lobeBits >> 16) & ByteMask) * InvByteMax;
        float limbusDarkening = (float)((lobeBits >> 24) & ByteMask) * InvByteMax;

        uint extraBits = AsUInt(packedCharacter.w);
        Float3 charResponse = baseResponse;
        if (kind == KindLayered)
        {
            float rotation = ((float)((header >> 12) & ByteMask) - 127.0f) * (Pi / 254.0f);
            float filmNm = (float)(header >> 20) * 0.5f;
            Float4 optical = new Float4(scatterColor * scatterColor * 16.0f, 1.0f + 2.0f * limbusDarkening);
            Float4 coat = new Float4(secondaryLobeWeight, transmissionStrength * 0.5f,
                1.0f + (float)((extraBits >> 20) & 63u) / 31.5f,
                ((float)((lobeBits >> 16) & ByteMask) - 127.0f) / 127.0f);
            Float4 layers = new Float4(rotation, subsurfaceStrength * 0.5f, (float)(extraBits >> 26) / 63.0f,
                (float)((extraBits >> 16) & 15u) / 15.0f);
            Float4 sheen = new Float4((float)(extraBits & 15u), (float)((extraBits >> 4) & 15u),
                (float)((extraBits >> 8) & 15u), (float)((extraBits >> 12) & 15u)) / 15.0f;
            charResponse = LayeredResponse(nn, StableCharacterTangent(nn), vv, ll, color, metallic, roughness,
                new Float4(1.0f, 1.0f, filmNm, -11.0f), optical, coat, layers, sheen, new Float4(1.0f), baseResponse);
        }
        else if (kind == 1u || kind == 3u || kind == 4u || kind == 5u)
        {
            Float3 brush = StableCharacterTangent(nn);
            if (kind == 3u)
            {
                brush = BrushingAxis(nn, brush, packedCharacter.w);
            }
            charResponse = EvaluateCharacterOrPrincipledResponse(nn, brush, Cross(nn, brush), vv, ll,
                color, metallic, roughness, new Float4(1.0f, packedCharacter.w, packedCharacter.w, -(float)kind),
                new Float4(0.0f), new Float4(0.0f), new Float4(0.0f), 0.0f, baseResponse);
        }
        else if (kind == KindSkin)
        {
            Float3 radiusMm = new Float3(
                (float)(extraBits & ByteMask) * InvByteMax * 8.0f,
                (float)((extraBits >> 8) & ByteMask) * InvByteMax * 8.0f,
                (float)((extraBits >> 16) & ByteMask) * InvByteMax * 8.0f);
            float thicknessMeters = (float)((extraBits >> 24) & ByteMask) * InvByteMax * 0.2f;
            charResponse = SkinDiffusionDualLobeResponse(
                nn, vv, ll, color,
                scatterColor,
                radiusMm,
                subsurfaceStrength,
                1.25f,
                primaryRoughness,
                secondaryRoughness,
                secondaryLobeWeight,
                transmissionStrength,
                thicknessMeters,
                0.0f);
        }
        else if (kind == KindEyeCornea)
        {
            float corneaIor = 1.0f + (float)(extraBits & ByteMask) * InvByteMax;
            float irisDepth = (float)((extraBits >> 8) & ByteMask) * InvByteMax;
            charResponse = EyeCorneaResponse(
                nn, vv, ll, color,
                scatterColor,
                corneaIor,
                irisDepth,
                limbusDarkening,
                primaryRoughness,
                subsurfaceStrength);
        }
        else if (kind == KindHairFiber)
        {
            float cuticleShift = (float)(extraBits & ByteMask) * InvByteMax * 0.70f - 0.35f;
            Float3 tangent = StableCharacterTangent(nn);
            charResponse = HairFiberResponse(
                nn, tangent, vv, ll, color,
                scatterColor,
                cuticleShift,
                transmissionStrength,
                selfShadowStrength,
                primaryRoughness,
                secondaryRoughness,
                0.0f);
        }
        else if (kind == KindFabric)
        {
            charResponse = FabricResponse(
                nn, vv, ll, color,
                scatterColor,
                primaryRoughness,
                secondaryRoughness,
                subsurfaceStrength,
                transmissionStrength,
                0.0f);
        }

        Float3 blendedResponse = Lerp(baseResponse, charResponse, Saturate(blendWeight));
        Float3 brdf = blendedResponse / nDotL;
        float pdf = cosine < 0.0f ? sheetProbability * nDotL * InvPi : baseEval.w * (1.0f - sheetProbability);
        return new Float4(brdf.x, brdf.y, brdf.z, pdf);
    }

    /// <summary>
    /// Samples an outgoing direction using the exact same sampling roughness and mixture PDF returned by
    /// <see cref="EvaluateCharacter"/>.
    /// </summary>
    public static Float3 SampleCharacter(
        Float3 n,
        Float3 v,
        Float3 color,
        float metallic,
        float roughness,
        Float4 packedCharacter,
        float select,
        float u,
        float w)
    {
        uint header = AsUInt(packedCharacter.x);
        uint kind = header & KindMask;
        float blendWeight = (float)((header >> 4) & ByteMask) * InvByteMax;
        float samplingRoughness = CharacterSamplingRoughness(roughness, header, kind, blendWeight);
        float probability = SheetProbability(packedCharacter, metallic);
        if (select < probability)
        {
            Float3 axis = StableCharacterTangent(n);
            float angle = 2.0f * Pi * w;
            return (axis * Cos(angle) + Cross(n, axis) * Sin(angle)) * Sqrt(Saturate(u))
                - n * Sqrt(Saturate(1.0f - u));
        }
        return Sample(n, v, color, metallic, samplingRoughness, (select - probability) / (1.0f - probability), u, w);
    }

    /// <summary>Evaluates a rough dielectric reflection/transmission BSDF and its Fresnel-mixture PDF.</summary>
    public static Float4 EvaluateDielectric(
        Float3 n,
        Float3 v,
        Float3 l,
        float roughness,
        float etaIncident,
        float etaTransmitted)
    {
        n = NormalizeOrZero(n);
        v = NormalizeOrZero(v);
        l = NormalizeOrZero(l);
        float nDotV = Dot(n, v);
        float nDotL = Dot(n, l);
        if (nDotV <= 0.0f || Abs(nDotL) <= 1e-7f ||
            etaIncident <= 0.0f || etaTransmitted <= 0.0f)
        {
            return new Float4(0.0f);
        }

        bool reflection = nDotL > 0.0f;
        float eta = etaTransmitted / etaIncident;
        Float3 halfSum = reflection ? v + l : v + l * eta;
        if (Dot(halfSum, halfSum) <= 1e-10f)
        {
            return new Float4(0.0f);
        }
        Float3 h = Normalize(halfSum);
        if (Dot(n, h) < 0.0f)
        {
            h = -h;
        }

        float nDotH = Max(Dot(n, h), 0.0f);
        float vDotH = Dot(v, h);
        float lDotH = Dot(l, h);
        if (nDotH <= 1e-7f || vDotH <= 1e-7f ||
            (reflection && lDotH <= 0.0f) || (!reflection && lDotH >= 0.0f))
        {
            return new Float4(0.0f);
        }

        float fresnel = DielectricFresnel(vDotH, etaIncident, etaTransmitted);
        float r = Clamp(roughness, 0.04f, 1.0f);
        float alpha = r * r;
        float alphaSquared = alpha * alpha;
        float denominator = nDotH * nDotH * (alphaSquared - 1.0f) + 1.0f;
        float distribution = alphaSquared / (Pi * denominator * denominator);
        float geometry = SmithGgx(Abs(nDotV), alphaSquared) * SmithGgx(Abs(nDotL), alphaSquared);
        if (reflection)
        {
            float pdf = fresnel * distribution * nDotH / (4.0f * Abs(vDotH));
            float value = fresnel * distribution * geometry /
                (4.0f * Abs(nDotV * nDotL));
            return new Float4(value, value, value, pdf);
        }

        float transmissionDenominator = vDotH + eta * lDotH;
        float denominatorSquared = transmissionDenominator * transmissionDenominator;
        if (denominatorSquared <= 1e-12f)
        {
            return new Float4(0.0f);
        }
        float etaSquared = eta * eta;
        float jacobian = Abs(etaSquared * lDotH / denominatorSquared);
        float pdfTransmission = (1.0f - fresnel) * distribution * nDotH * jacobian;
        float valueTransmission = (1.0f - fresnel) * distribution * geometry *
            Abs(vDotH * lDotH) * etaSquared /
            (Abs(nDotV * nDotL) * denominatorSquared);
        return new Float4(valueTransmission, valueTransmission, valueTransmission, pdfTransmission);
    }

    /// <summary>Samples a GGX microfacet normal and chooses its reflection or Snell refraction by exact Fresnel.</summary>
    public static Float3 SampleDielectric(
        Float3 n,
        Float3 v,
        float roughness,
        float etaIncident,
        float etaTransmitted,
        float select,
        float u,
        float w)
    {
        n = NormalizeOrZero(n);
        v = NormalizeOrZero(v);
        if (Dot(n, n) <= 0.0f || Dot(n, v) <= 0.0f ||
            etaIncident <= 0.0f || etaTransmitted <= 0.0f)
        {
            return new Float3(0.0f);
        }

        float r = Clamp(roughness, 0.04f, 1.0f);
        float alpha = r * r;
        float alphaSquared = alpha * alpha;
        float sampleU = Clamp(u, 0.0f, 1.0f);
        float sampleW = Clamp(w, 0.0f, 1.0f);
        float cosTheta = Sqrt((1.0f - sampleU) / (1.0f + (alphaSquared - 1.0f) * sampleU));
        float sinTheta = Sqrt(Max(1.0f - cosTheta * cosTheta, 0.0f));
        float phi = 2.0f * Pi * sampleW;
        BuildBasis(n, out Float3 tangent, out Float3 bitangent);
        Float3 h = Normalize(
            tangent * (sinTheta * Cos(phi)) +
            bitangent * (sinTheta * Sin(phi)) +
            n * cosTheta);
        if (Dot(v, h) < 0.0f)
        {
            h = -h;
        }

        float fresnel = DielectricFresnel(Dot(v, h), etaIncident, etaTransmitted);
        Float3 refracted = Refract(-v, h, etaIncident / etaTransmitted);
        if (Dot(refracted, refracted) <= 1e-8f || select < fresnel)
        {
            Float3 reflected = Normalize(Reflect(-v, h));
            return Dot(n, reflected) > 0.0f ? reflected : new Float3(0.0f);
        }
        return refracted;
    }

    /// <summary>Exact unpolarized dielectric Fresnel, including total internal reflection.</summary>
    public static float DielectricFresnel(float cosineIncident, float etaIncident, float etaTransmitted)
    {
        float cosine = Clamp(Abs(cosineIncident), 0.0f, 1.0f);
        float sinTransmittedSquared = (etaIncident / etaTransmitted) * (etaIncident / etaTransmitted) *
            Max(1.0f - cosine * cosine, 0.0f);
        if (sinTransmittedSquared >= 1.0f)
        {
            return 1.0f;
        }
        float cosineTransmitted = Sqrt(Max(1.0f - sinTransmittedSquared, 0.0f));
        float sNumerator = etaIncident * cosine - etaTransmitted * cosineTransmitted;
        float sDenominator = etaIncident * cosine + etaTransmitted * cosineTransmitted;
        float pNumerator = etaTransmitted * cosine - etaIncident * cosineTransmitted;
        float pDenominator = etaTransmitted * cosine + etaIncident * cosineTransmitted;
        float s = sNumerator / Max(Abs(sDenominator), 1e-8f);
        float p = pNumerator / Max(Abs(pDenominator), 1e-8f);
        return Saturate(0.5f * (s * s + p * p));
    }

    private static Float3 Refract(Float3 incident, Float3 normal, float eta)
    {
        float cosine = -Dot(normal, incident);
        float discriminant = 1.0f - eta * eta * (1.0f - cosine * cosine);
        if (discriminant <= 0.0f)
        {
            return new Float3(0.0f);
        }
        return Normalize(incident * eta + normal * (eta * cosine - Sqrt(discriminant)));
    }

    private static float CharacterSamplingRoughness(
        float roughness,
        uint header,
        uint kind,
        float blendWeight)
    {
        if (header == 0u || kind == 0u || kind == KindLayered || blendWeight <= 0.0f)
        {
            return Clamp(roughness, 0.04f, 1.0f);
        }

        float primaryRoughness = (float)((header >> 12) & ByteMask) * InvByteMax;
        return Clamp(primaryRoughness, 0.1f, 1.0f);
    }

    private static Float3 StableCharacterTangent(Float3 n)
    {
        Float3 axis = Abs(n.y) < 0.99f
            ? new Float3(0.0f, 1.0f, 0.0f)
            : new Float3(1.0f, 0.0f, 0.0f);
        return NormalizeOrZero(Cross(axis, n));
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
