using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

/// <summary>
/// Declares the energy-conserving metallic-roughness BRDF shared by the built-in lighting models, published as the
/// <c>Hlsl/Aibou/Lighting/Brdf.hlsli</c> and <c>Wgsl/Aibou/Lighting/Brdf.wgsli</c> include files.
/// </summary>
[ShaderModule("Aibou/Lighting/Brdf")]
internal static partial class BrdfModule
{
    /// <summary>
    /// Evaluates Lambert diffuse plus a GGX distribution, Smith-Schlick geometry, and Schlick Fresnel specular lobe.
    /// </summary>
    /// <param name="n">The unit surface normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the light.</param>
    /// <param name="baseColor">The linear base color.</param>
    /// <param name="metallic">The metalness.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <returns>The reflected radiance per unit incident radiance, including the cosine term.</returns>
    internal static Float3 EvaluateBrdf(Float3 n, Float3 v, Float3 l, Float3 baseColor, float metallic, float roughness)
    {
        float nDotL = Saturate(Dot(n, l));
        if (nDotL <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 hv = v + l;
        Float3 h = Dot(hv, hv) > 1e-8f ? Normalize(hv) : n;
        float nDotV = Clamp(Dot(n, v), 0.001f, 1.0f);
        float nDotH = Saturate(Dot(n, h));
        float vDotH = Saturate(Dot(v, h));
        float m = Saturate(metallic);
        float r = Clamp(roughness, 0.04f, 1.0f);
        Float3 f0 = Lerp(new Float3(0.04f), baseColor, m);
        Float3 f = f0 + (1.0f - f0) * Pow(1.0f - vDotH, 5.0f);
        float a = r * r;
        float a2 = a * a;
        float denom = nDotH * nDotH * (a2 - 1.0f) + 1.0f;
        float d = a2 / Max(3.14159265f * denom * denom, 0.0001f);
        float k = (r + 1.0f) * (r + 1.0f) / 8.0f;
        float g = (nDotV / (nDotV * (1.0f - k) + k)) * (nDotL / (nDotL * (1.0f - k) + k));
        Float3 specular = (d * g * f) / Max(4.0f * nDotV * nDotL, 0.001f);
        Float3 kD = (1.0f - f) * (1.0f - m);
        return (kD * baseColor / 3.14159265f + specular) * nDotL;
    }

    /// <summary>
    /// Evaluates the externally supplied direct-light response when the material opts in, otherwise using the built-in
    /// metallic-roughness BRDF.
    /// </summary>
    /// <param name="n">The unit surface normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the light.</param>
    /// <param name="baseColor">The linear base color.</param>
    /// <param name="metallic">The metalness used by the built-in response.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <returns>The reflected response including the light-facing cosine, but excluding radiance, attenuation, and visibility.</returns>
    internal static Float3 EvaluatePbrLight(Float3 n, Float3 v, Float3 l, Float3 baseColor, float metallic, float roughness)
    {
        if (ShaderDefines.IsDefined("AIBOU_LIGHT_EVALUATOR"))
        {
            return EvaluateLight(baseColor, n, v, l, roughness);
        }
        else
        {
            return EvaluateBrdf(n, v, l, baseColor, metallic, roughness);
        }
    }

    /// <summary>Evaluates the optional per-material direct-light response.</summary>
    [ShaderExtern("EvaluateLight", "EvaluateLight")]
    internal static Float3 EvaluateLight(Float3 baseColor, Float3 normal, Float3 viewDir, Float3 lightDir, float roughness) => default;
}