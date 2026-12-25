using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.IblModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalLightsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.ProbeGiModule;
using static Aibou.Rendering.Shaders.Modules.SurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares the physically based lighting model, published as the <c>Hlsl/Aibou/Lighting/Pbr.hlsli</c> and
/// <c>Wgsl/Aibou/Lighting/Pbr.wgsli</c> include files.
/// </summary>
[ShaderModule("Aibou/Lighting/Pbr")]
internal static partial class PbrModule
{
    /// <summary>
    /// Computes the diffuse irradiance from the sky (SH9 when baked, otherwise a sky/ground gradient) plus probe GI.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal.</param>
    /// <returns>The diffuse irradiance.</returns>
    internal static Float3 EvaluateDiffuseIrradiance(Float3 worldPos, Float3 n)
    {
        Float3 diffuseIrr;
        if ((lightingConst.TexIndices.w & 2u) != 0u)
        {
            diffuseIrr = EvalSh9(n);
        }
        else
        {
            Float3 skyColor = new Float3(0.28f, 0.36f, 0.52f);
            Float3 groundColor = new Float3(0.16f, 0.14f, 0.14f);
            diffuseIrr = Lerp(groundColor, skyColor, n.y * 0.5f + 0.5f) * 3.14159265f;
        }

        if ((lightingConst.TexIndices.w & 4u) != 0u)
        {
            diffuseIrr += SampleProbeGi(worldPos, n) * lightingConst.SkyParams.z;
        }

        return diffuseIrr;
    }

    /// <summary>Evaluates direction-independent sky and probe L0 irradiance, using the sky gradient average when unbaked.</summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <returns>The flat diffuse irradiance.</returns>
    internal static Float3 EvaluateFlatDiffuseIrradiance(Float3 worldPos)
    {
        Float3 diffuseIrr = (lightingConst.TexIndices.w & 2u) != 0u
            ? Max(lightingConst.SkySh9[0].xyz * 0.28209479f, new Float3(0.0f))
            : new Float3(0.22f, 0.25f, 0.33f) * 3.14159265f;
        if ((lightingConst.TexIndices.w & 4u) != 0u)
        {
            diffuseIrr += SampleProbeGi(worldPos, new Float3(0.0f)) * lightingConst.SkyParams.z;
        }

        return diffuseIrr;
    }

    /// <summary>
    /// Shades a surface with the metallic-roughness model, splitting the result into direct and indirect radiance.
    /// </summary>
    /// <param name="s">The surface output.</param>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the directional light.</param>
    /// <param name="shadowFactor">The directional light visibility.</param>
    /// <param name="directColor">When this method returns, contains the direct and emitted radiance.</param>
    /// <param name="indirectColor">When this method returns, contains the indirect radiance.</param>
    internal static void ShadePbrSurface(SurfaceOutput s, Float3 worldPos, uint objectIndex, Float3 v, Float3 l, float shadowFactor, out Float3 directColor, out Float3 indirectColor)
    {
        Float3 n = Normalize(s.Normal);
        float nDotV = Max(Dot(n, v), 0.001f);
        float metallic = Saturate(s.Metallic);
        float roughness = Clamp(s.Roughness, 0.04f, 1.0f);
        Float3 f0 = Lerp(new Float3(0.04f), s.BaseColor, metallic);
        Float3 direct = EvaluatePbrLight(n, v, l, s.BaseColor, metallic, roughness) * frameConst.LightColor.xyz * frameConst.LightColor.w * shadowFactor;
        direct += EvaluateLocalLights(worldPos, n, v, s.BaseColor, metallic, roughness, objectIndex);
        direct += s.Emissive;
        Float3 diffuseIrr = EvaluateDiffuseIrradiance(worldPos, n);
        Float3 kDIndirect = (1.0f - f0) * (1.0f - metallic);
        Float3 diffuseIndirect = kDIndirect * (s.BaseColor / 3.14159265f) * diffuseIrr;
        Float3 specIndirect = new Float3(0.0f);
        if ((lightingConst.TexIndices.w & 2u) != 0u && lightingConst.TexIndices.y != InvalidTextureIndex)
        {
            Float3 r = Reflect(-v, n);
            Float3 specEnv = SampleIblAtlas(r, roughness) * lightingConst.SkyParams.y;
            Float2 brdf = EnvBrdfApprox(roughness, nDotV);
            specIndirect = specEnv * (f0 * brdf.x + brdf.y);
        }

        directColor = direct;
        indirectColor = (diffuseIndirect + specIndirect) * s.Occlusion;
    }
}
