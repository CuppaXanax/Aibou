using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>CPU/GPU-callable physical material lobes shared by principled surface implementations.</summary>
[ShaderModule("Aibou/Lighting/PrincipledLobes")]
internal static partial class PrincipledLobes
{
    private const float PrincipledPi = 3.14159265f;
    private const float Epsilon = 1e-6f;

    /// <summary>Orthonormal brushing axis with a deterministic fallback for meshes without tangents.</summary>
    internal static Float3 BrushingAxis(Float3 n, Float3 tangent, float rotation)
    {
        Float3 axis = tangent - n * Dot(tangent, n);
        if (Dot(axis, axis) < Epsilon)
        {
            axis = Cross(Abs(n.y) < 0.99f ? new Float3(0.0f, 1.0f, 0.0f) : new Float3(1.0f, 0.0f, 0.0f), n);
        }
        axis = Normalize(axis);
        return axis * Cos(rotation) + Cross(n, axis) * Sin(rotation);
    }

    internal static float CoatReflectance(float ior, float cosine)
    {
        float root = (ior - 1.0f) / (ior + 1.0f);
        return root * root + (1.0f - root * root) * Pow(1.0f - Saturate(cosine), 5.0f);
    }

    internal static Float3 FilmReflectance(Float3 f0, float cosine, float ior, float nm, float weight)
    {
        if (weight <= 0.0f || nm <= 0.0f)
        {
            return f0;
        }
        return Lerp(f0, EvaluateIridescence(f0, cosine, ior, nm), weight);
    }

    /// <summary>
    /// Reciprocal sheet response. Coat and sheen attenuate the lower lobes on entry and exit.
    /// Optical contains RGB absorption and film IOR; coat contains weight, roughness, IOR and anisotropy;
    /// layers contains rotation, transmission, film and sheen. Mask RGBA scales coat, sheen, transmission, film.
    /// </summary>
    internal static Float3 LayeredResponse(
        Float3 n, Float3 tangent, Float3 v, Float3 l, Float3 color, float metallic, float roughness,
        Float4 profile, Float4 optical, Float4 coat, Float4 layers, Float4 sheen, Float4 mask, Float3 baseResponse)
    {
        float coatWeight = coat.x * mask.x;
        float sheenWeight = layers.w * mask.y;
        float transmission = layers.y * mask.z;
        float filmWeight = layers.z * mask.w;
        float nv = Saturate(Dot(n, v));
        float nl = Dot(n, l);
        float mu = Saturate(Abs(nl));
        float coatPass = (1.0f - coatWeight * CoatReflectance(coat.z, nv)) *
                     (1.0f - coatWeight * CoatReflectance(coat.z, mu));
        float sheenLoss = sheenWeight * (0.08f + 0.42f * Pow(1.0f - Min(nv, mu), 4.0f));
        Float3 response = baseResponse;
        if (nl < 0.0f)
        {
            Float3 tr = EvaluateAbsorption(optical.xyz, profile.y);
            Float3 fBack = FilmReflectance(new Float3(0.04f), 0.5f * (nv + mu), optical.w, profile.z, filmWeight);
            tr *= (1.0f - SchlickFresnel(fBack, nv)) * (1.0f - SchlickFresnel(fBack, mu));
            response = EvaluateTransmission(n, v, l, tr) * (transmission * (1.0f - metallic));
        }
        else if (Abs(coat.w) > 0.0f || transmission > 0.0f || (filmWeight > 0.0f && profile.z > 0.0f))
        {
            Float3 t = BrushingAxis(n, tangent, layers.x);
            float vh = Sqrt(Saturate(0.5f * (1.0f + Dot(v, l))));
            Float3 f0 = FilmReflectance(Lerp(new Float3(0.04f), color, metallic), vh, optical.w, profile.z, filmWeight);
            Float3 diffuse = (1.0f - SchlickFresnel(f0, vh)) * color *
                ((1.0f - metallic) * (1.0f - transmission) * mu / PrincipledPi);
            response = diffuse + EvaluateAnisotropicGgx(n, t, Cross(n, t), v, l, f0, roughness, coat.w);
        }

        response *= 1.0f - sheenLoss;
        if (sheenWeight > 0.0f)
        {
            response += EvaluateFabric(n, v, l, sheen.xyz, sheenWeight, sheen.w);
        }
        response *= coatPass;
        if (coatWeight > 0.0f)
        {
            response += EvaluateCoat(n, v, l, coatWeight, coat.y, coat.z);
        }
        return Lerp(baseResponse, response, Saturate(profile.x));
    }

    /// <summary>Evaluates the existing metallic-roughness diffuse/GGX response, including the light-facing cosine.</summary>
    internal static Float3 EvaluateDiffuseGgx(
        Float3 n,
        Float3 v,
        Float3 l,
        Float3 baseColor,
        float metallic,
        float roughness) =>
        EvaluateBrdf(n, v, l, baseColor, metallic, roughness);

    /// <summary>
    /// Evaluates a dielectric clearcoat GGX reflection lobe, including the light-facing cosine.
    /// </summary>
    /// <param name="n">Unit normal.</param>
    /// <param name="v">Unit direction to the viewer.</param>
    /// <param name="l">Unit direction to the light.</param>
    /// <param name="coatWeight">The clearcoat layer weight in [0, 1].</param>
    /// <param name="coatRoughness">The perceptual roughness of the coat.</param>
    /// <param name="coatIor">The index of refraction of the coat.</param>
    internal static Float3 EvaluateCoat(
        Float3 n,
        Float3 v,
        Float3 l,
        float coatWeight,
        float coatRoughness,
        float coatIor)
    {
        float weight = Saturate(coatWeight);
        float ior = Clamp(coatIor, 1.0f, 3.0f);
        float f0 = (ior - 1.0f) / (ior + 1.0f);
        f0 *= f0;
        return EvaluateIsotropicGgx(n, v, l, new Float3(f0), weight, coatRoughness);
    }

    /// <summary>
    /// Evaluates a reciprocal Charlie-distribution fabric sheen lobe, including the light-facing cosine.
    /// </summary>
    /// <param name="n">Unit normal.</param>
    /// <param name="v">Unit direction to the viewer.</param>
    /// <param name="l">Unit direction to the light.</param>
    /// <param name="sheenColor">The linear RGB sheen reflectance.</param>
    /// <param name="sheenWeight">The sheen layer weight in [0, 1].</param>
    /// <param name="roughness">The perceptual sheen roughness.</param>
    internal static Float3 EvaluateFabric(
        Float3 n,
        Float3 v,
        Float3 l,
        Float3 sheenColor,
        float sheenWeight,
        float roughness)
    {
        float nDotV = Dot(n, v);
        float nDotL = Dot(n, l);
        if (nDotV <= 0.0f || nDotL <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 halfSum = v + l;
        float halfLengthSquared = Dot(halfSum, halfSum);
        if (halfLengthSquared <= Epsilon)
        {
            return new Float3(0.0f);
        }

        Float3 h = halfSum * Rsqrt(halfLengthSquared);
        float nDotH = Saturate(Dot(n, h));
        float vDotH = Saturate(Dot(v, h));
        float r = Clamp(roughness, 0.1f, 1.0f);
        float alpha = r * r;
        float sinThetaH = Sqrt(Max(1.0f - nDotH * nDotH, 0.0f));
        float distribution = (2.0f + 1.0f / alpha) * Pow(sinThetaH, 1.0f / alpha) / (2.0f * PrincipledPi);
        float geometryDenominator = Max(nDotL + nDotV - nDotL * nDotV, Epsilon);
        Float3 color = Saturate(sheenColor);
        Float3 fresnel = color + (new Float3(1.0f) - color) * Pow(1.0f - vDotH, 5.0f);
        return fresnel * (Saturate(sheenWeight) * distribution * nDotL / (4.0f * geometryDenominator));
    }

    /// <summary>
    /// Evaluates anisotropic GGX microfacet reflection in the supplied tangent frame, including the light-facing cosine.
    /// </summary>
    /// <param name="n">Unit normal.</param>
    /// <param name="v">Unit direction to the viewer.</param>
    /// <param name="l">Unit direction to the light.</param>
    /// <param name="tangent">Unit tangent aligned with the roughness axis.</param>
    /// <param name="bitangent">Unit bitangent orthogonal to tangent and normal.</param>
    /// <param name="f0">The normal-incidence RGB reflectance.</param>
    /// <param name="roughness">The perceptual geometric-mean roughness.</param>
    /// <param name="anisotropy">Signed anisotropy in [-0.99, 0.99].</param>
    internal static Float3 EvaluateAnisotropicGgx(
        Float3 n,
        Float3 tangent,
        Float3 bitangent,
        Float3 v,
        Float3 l,
        Float3 f0,
        float roughness,
        float anisotropy)
    {
        float nDotV = Dot(n, v);
        float nDotL = Dot(n, l);
        if (nDotV <= 0.0f || nDotL <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 halfSum = v + l;
        float halfLengthSquared = Dot(halfSum, halfSum);
        if (halfLengthSquared <= Epsilon)
        {
            return new Float3(0.0f);
        }

        Float3 h = halfSum * Rsqrt(halfLengthSquared);
        float nDotH = Saturate(Dot(n, h));
        float tDotH = Dot(tangent, h);
        float bDotH = Dot(bitangent, h);
        float alpha = Clamp(roughness, 0.04f, 1.0f);
        alpha *= alpha;
        float a = Clamp(anisotropy, -0.99f, 0.99f);
        float aspect = Sqrt(Max(1.0f - 0.9f * Abs(a), 0.1f));
        float alphaT = Max(alpha * (a < 0.0f ? aspect : 1.0f / aspect), 0.001f);
        float alphaB = Max(alpha * (a < 0.0f ? 1.0f / aspect : aspect), 0.001f);

        float scaledT = tDotH / alphaT;
        float scaledB = bDotH / alphaB;
        float distributionDenominator = scaledT * scaledT + scaledB * scaledB + nDotH * nDotH;
        float distribution = 1.0f / Max(PrincipledPi * alphaT * alphaB * distributionDenominator * distributionDenominator, Epsilon);
        float geometry = SmithAnisotropic(n, tangent, bitangent, v, alphaT, alphaB) *
                         SmithAnisotropic(n, tangent, bitangent, l, alphaT, alphaB);
        Float3 fresnel = SchlickFresnel(Saturate(f0), Saturate(Dot(v, h)));
        return fresnel * (distribution * geometry / Max(4.0f * nDotV, Epsilon));
    }

    /// <summary>Evaluates Beer-Lambert transmittance from an RGB absorption coefficient and path length.</summary>
    /// <param name="absorptionCoefficient">Per-channel absorption coefficient in inverse distance units.</param>
    /// <param name="distance">The traversed distance in matching units.</param>
    internal static Float3 EvaluateAbsorption(Float3 absorptionCoefficient, float distance)
    {
        Float3 sigma = Max(absorptionCoefficient, new Float3(0.0f));
        float d = Max(distance, 0.0f);
        return Exp(sigma * -d);
    }

    /// <summary>
    /// Evaluates reciprocal Lambertian transmission through a thin or diffusely transmitting sheet.
    /// </summary>
    /// <remarks>
    /// View and light must lie on opposite sides of the oriented normal. The result includes absolute N·L and
    /// integrates to the supplied transmittance over the transmitted hemisphere.
    /// </remarks>
    internal static Float3 EvaluateTransmission(Float3 n, Float3 v, Float3 l, Float3 transmittance)
    {
        float nDotV = Dot(n, v);
        float nDotL = Dot(n, l);
        if (nDotV * nDotL >= 0.0f)
        {
            return new Float3(0.0f);
        }

        return Saturate(transmittance) * (Abs(nDotL) / PrincipledPi);
    }

    /// <summary>
    /// Estimates the RGB thin-film Fresnel reflectance using a scalar Airy interference approximation.
    /// </summary>
    /// <param name="substrateF0">Normal-incidence RGB reflectance of the uncoated substrate.</param>
    /// <param name="cosTheta">Cosine of the incident angle.</param>
    /// <param name="filmIor">Thin-film index of refraction.</param>
    /// <param name="thicknessNm">Film thickness in nanometres.</param>
    internal static Float3 EvaluateIridescence(
        Float3 substrateF0,
        float cosTheta,
        float filmIor,
        float thicknessNm)
    {
        float ior = Clamp(filmIor, 1.0f, 3.0f);
        float cosine = Sqrt(Max(1.0f - (1.0f - Saturate(cosTheta) * Saturate(cosTheta)) / (ior * ior), 0.0f));
        float thickness = Clamp(thicknessNm, 0.0f, 2000.0f);
        Float3 f0 = Clamp(substrateF0, new Float3(0.0f), new Float3(0.99f));
        return new Float3(
            ThinFilmChannel(f0.x, cosine, ior, thickness, 610.0f),
            ThinFilmChannel(f0.y, cosine, ior, thickness, 550.0f),
            ThinFilmChannel(f0.z, cosine, ior, thickness, 460.0f));
    }

    private static Float3 EvaluateIsotropicGgx(Float3 n, Float3 v, Float3 l, Float3 f0, float weight, float roughness)
    {
        float nDotV = Dot(n, v);
        float nDotL = Dot(n, l);
        if (nDotV <= 0.0f || nDotL <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 halfSum = v + l;
        float halfLengthSquared = Dot(halfSum, halfSum);
        if (halfLengthSquared <= Epsilon)
        {
            return new Float3(0.0f);
        }

        Float3 h = halfSum * Rsqrt(halfLengthSquared);
        float nDotH = Saturate(Dot(n, h));
        float vDotH = Saturate(Dot(v, h));
        float alpha = Clamp(roughness, 0.04f, 1.0f);
        alpha *= alpha;
        float alphaSquared = alpha * alpha;
        float denominator = nDotH * nDotH * (alphaSquared - 1.0f) + 1.0f;
        float distribution = alphaSquared / Max(PrincipledPi * denominator * denominator, Epsilon);
        float geometry = SmithGgx(nDotV, alphaSquared) * SmithGgx(nDotL, alphaSquared);
        Float3 fresnel = SchlickFresnel(Saturate(f0), vDotH);
        return fresnel * (Saturate(weight) * distribution * geometry / Max(4.0f * nDotV, Epsilon));
    }

    private static Float3 SchlickFresnel(Float3 f0, float cosine)
    {
        float grazing = Pow(1.0f - Saturate(cosine), 5.0f);
        return f0 + (new Float3(1.0f) - f0) * grazing;
    }

    private static float SmithGgx(float nDotDirection, float alphaSquared)
    {
        float nDotDirectionSquared = nDotDirection * nDotDirection;
        float root = Sqrt(alphaSquared + (1.0f - alphaSquared) * nDotDirectionSquared);
        return 2.0f * nDotDirection / Max(nDotDirection + root, Epsilon);
    }

    private static float SmithAnisotropic(
        Float3 n,
        Float3 tangent,
        Float3 bitangent,
        Float3 direction,
        float alphaT,
        float alphaB)
    {
        float nDotDirection = Max(Dot(n, direction), Epsilon);
        float tDotDirection = Dot(tangent, direction);
        float bDotDirection = Dot(bitangent, direction);
        float slopeSquared = (alphaT * alphaT * tDotDirection * tDotDirection +
                              alphaB * alphaB * bDotDirection * bDotDirection) /
                             (nDotDirection * nDotDirection);
        return 2.0f / (1.0f + Sqrt(1.0f + slopeSquared));
    }

    private static float ThinFilmChannel(float substrateF0, float cosFilm, float filmIor, float thicknessNm, float wavelengthNm)
    {
        float substrateRoot = Sqrt(Clamp(substrateF0, 0.0f, 0.99f));
        float substrateIor = (1.0f + substrateRoot) / Max(1.0f - substrateRoot, Epsilon);
        float r01 = (1.0f - filmIor) / (1.0f + filmIor);
        float r12 = (filmIor - substrateIor) / (filmIor + substrateIor);
        float phase = 4.0f * PrincipledPi * filmIor * thicknessNm * cosFilm / wavelengthNm;
        float interference = 2.0f * r01 * r12 * Cos(phase);
        float numerator = r01 * r01 + r12 * r12 + interference;
        float denominator = 1.0f + r01 * r01 * r12 * r12 + interference;
        return Saturate(numerator / Max(denominator, Epsilon));
    }
}
