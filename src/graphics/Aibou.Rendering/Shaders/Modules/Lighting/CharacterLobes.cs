using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Pure per-surface lighting responses for stylized characters, published as the
/// <c>Hlsl/Aibou/Lighting/CharacterLobes.hlsli</c> and <c>Wgsl/Aibou/Lighting/CharacterLobes.wgsli</c> includes.
/// </summary>
/// <remarks>
/// Inputs are shading-space directions; normal, view, light, and hair tangent should be unit length. These routines
/// read no renderer state and share their arithmetic between CPU callers and generated GPU shaders.
/// </remarks>
[ShaderModule("Aibou/Lighting/CharacterLobes")]
internal static partial class CharacterLobes
{
    /// <summary>Evaluates a wrapped diffuse and back-scatter response for skin.</summary>
    /// <param name="normal">The unit surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="lightDir">The unit direction toward the light.</param>
    /// <param name="albedo">The diffuse skin color.</param>
    /// <param name="scatterColor">The color of light scattered through the skin.</param>
    /// <param name="wrap">The terminator wrap amount in [0, 1].</param>
    /// <param name="scatterStrength">The back-scatter scale in [0, 1].</param>
    /// <param name="shadow">The light visibility in [0, 1].</param>
    /// <returns>The skin response before multiplication by incident light radiance.</returns>
    internal static Float3 SkinResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 albedo,
        Float3 scatterColor,
        float wrap,
        float scatterStrength,
        float shadow)
    {
        float nDotL = Dot(normal, lightDir);
        float wrappedDiffuse = Saturate((nDotL + Saturate(wrap)) / (1.0f + Saturate(wrap)));
        float backScatter = Pow(Saturate(Dot(viewDir, -lightDir)), 4.0f)
            * Saturate(-nDotL / (1.0f + Saturate(wrap)))
            * Saturate(scatterStrength);
        return (albedo * wrappedDiffuse + scatterColor * backScatter) * Saturate(shadow);
    }

    /// <summary>Evaluates diffuse iris lighting and a roughness-controlled corneal highlight.</summary>
    /// <param name="normal">The unit eye-surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="lightDir">The unit direction toward the light.</param>
    /// <param name="irisColor">The iris or sclera diffuse color.</param>
    /// <param name="corneaColor">The corneal reflection color.</param>
    /// <param name="roughness">The corneal roughness in [0, 1].</param>
    /// <returns>The eye response before multiplication by incident light radiance.</returns>
    internal static Float3 EyeResponse(
        Float3 normal,
        Float3 viewDir,
        Float3 lightDir,
        Float3 irisColor,
        Float3 corneaColor,
        float roughness)
    {
        Float3 halfSum = viewDir + lightDir;
        Float3 halfVector = Dot(halfSum, halfSum) > 1e-8f ? Normalize(halfSum) : normal;
        float nDotL = Saturate(Dot(normal, lightDir));
        float exponent = Lerp(128.0f, 12.0f, Saturate(roughness) * Saturate(roughness));
        float cornea = Pow(Saturate(Dot(normal, halfVector)), exponent) * nDotL;
        return irisColor * nDotL + corneaColor * cornea;
    }

    /// <summary>Evaluates diffuse hair lighting and two offset, anisotropic strand highlights.</summary>
    /// <param name="normal">The unit hair-surface normal.</param>
    /// <param name="tangent">The unit direction along the hair strands.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="lightDir">The unit direction toward the light.</param>
    /// <param name="baseColor">The diffuse hair color.</param>
    /// <param name="specularColor">The strand highlight color.</param>
    /// <param name="roughness">The strand roughness in [0, 1].</param>
    /// <returns>The hair response before multiplication by incident light radiance.</returns>
    internal static Float3 HairResponse(
        Float3 normal,
        Float3 tangent,
        Float3 viewDir,
        Float3 lightDir,
        Float3 baseColor,
        Float3 specularColor,
        float roughness)
    {
        Float3 halfSum = viewDir + lightDir;
        Float3 halfVector = Dot(halfSum, halfSum) > 1e-8f ? Normalize(halfSum) : normal;
        float nDotL = Saturate(Dot(normal, lightDir));
        float strandAlignment = Dot(tangent, halfVector);
        float sharpness = Lerp(48.0f, 8.0f, Saturate(roughness));
        float primary = Pow(Saturate(1.0f - Abs(strandAlignment - 0.22f)), sharpness);
        float secondary = Pow(Saturate(1.0f - Abs(strandAlignment + 0.38f)), sharpness * 0.45f);
        return (baseColor + specularColor * (primary + secondary)) * nDotL;
    }

    /// <summary>Maps a light-facing cosine into a soft, two-color stylized lighting ramp.</summary>
    /// <param name="nDotL">The cosine between the unit normal and light direction.</param>
    /// <param name="threshold">The center of the transition in cosine space.</param>
    /// <param name="softness">The transition half-width; values at or below zero become a crisp step.</param>
    /// <param name="shadowColor">The color on the shadow side of the ramp.</param>
    /// <param name="lightColor">The color on the lit side of the ramp.</param>
    /// <returns>The interpolated ramp color.</returns>
    internal static Float3 StylizedRamp(
        float nDotL,
        float threshold,
        float softness,
        Float3 shadowColor,
        Float3 lightColor)
    {
        float halfWidth = Max(softness, 1e-4f);
        float lit = Smoothstep(threshold - halfWidth, threshold + halfWidth, nDotL);
        return Lerp(shadowColor, lightColor, lit);
    }

    /// <summary>Returns a soft silhouette weight for an outline drawn around a surface.</summary>
    /// <param name="normal">The unit surface normal.</param>
    /// <param name="viewDir">The unit direction toward the viewer.</param>
    /// <param name="threshold">The maximum absolute normal/view cosine that receives an outline.</param>
    /// <param name="softness">The silhouette transition half-width.</param>
    /// <returns>One at a grazing silhouette and zero on a face-on surface.</returns>
    internal static float OutlineCoverage(Float3 normal, Float3 viewDir, float threshold, float softness)
    {
        float halfWidth = Max(softness, 1e-4f);
        float facing = Abs(Dot(normal, viewDir));
        return 1.0f - Smoothstep(threshold - halfWidth, threshold + halfWidth, facing);
    }
}
