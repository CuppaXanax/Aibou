using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.CharacterLobes;
using static Aibou.Rendering.Shaders.Modules.Lighting.PrincipledLobes;
using static Aibou.Rendering.Shaders.Modules.Lighting.WaterOptics;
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

    /// <summary>
    /// Computes diffuse indirect irradiance with explicit per-receiver UV2 baked lightmap participation.
    /// Only receivers that explicitly opt in (<c>(objectData[objectIndex].MotionHistoryPadding1 &amp; 1u) != 0u</c>)
    /// sample <c>bakedLightmapTex</c> and replace sky SH9/probe GI (preventing double counting), while unmapped
    /// or animated receivers with default UV2 <c>(0, 0)</c> preserve ProbeGi + Sky SH9 without leaking lightmap texels.
    /// </summary>
    internal static Float3 EvaluateDiffuseIrradiance(Float3 worldPos, Float3 n, Float2 uv2, uint objectIndex)
    {
        Float3 diffuseIrr = EvaluateDiffuseIrradiance(worldPos, n);
        if ((lightingConst.TexIndices.w & 16u) != 0u &&
            (objectData[objectIndex].MotionHistoryPadding1 & 1u) != 0u)
        {
            Float4 lm = SampleBakedLightmap(uv2);
            diffuseIrr = Lerp(diffuseIrr, lm.xyz * lightingConst.SkyParams.z, Saturate(lm.w));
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
    /// <param name="tangent">World-space strand or brushing direction.</param>
    /// <param name="uv2">Normalized secondary UV coordinates used for baked lightmap sampling.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the directional light.</param>
    /// <param name="shadowFactor">The directional light visibility.</param>
    /// <param name="directColor">When this method returns, contains the direct and emitted radiance.</param>
    /// <param name="indirectColor">When this method returns, contains the indirect radiance.</param>
    internal static void ShadePbrSurface(SurfaceOutput s, Float3 worldPos, Float3 tangent, Float2 uv2, uint objectIndex, Float3 v, Float3 l, float shadowFactor, out Float3 directColor, out Float3 indirectColor)
    {
        Float3 n = Normalize(s.Normal);
        float nDotV = Max(Dot(n, v), 0.001f);
        float metallic = Saturate(s.Metallic);
        float roughness = Clamp(s.Roughness, 0.04f, 1.0f);
        Float3 f0 = Lerp(new Float3(0.04f), s.BaseColor, metallic);
        Float3 response = EvaluatePbrLight(n, v, l, s.BaseColor, metallic, roughness);
        Float4 profile = objectData[objectIndex].ToonSubsurfaceProfile;
        if (profile.w == -10.0f)
        {
            Float3 wave = WaterNormal(worldPos.xz, frameConst.FogParams.zw, frameConst.LocalLightCounts.z, profile.x);
            Float3 solar = frameConst.LightColor.xyz * frameConst.LightColor.w * shadowFactor;
            directColor = WaterResponse(wave, v, l, solar, s.BaseColor, roughness) + s.Emissive;
            indirectColor = new Float3(0.0f);
            return;
        }
        float coverage = 1.0f;
        if (profile.w < 0.0f && profile.x > 0.0f)
        {
            Float3 t = tangent - n * Dot(n, tangent);
            if (Dot(t, t) < 1e-6f)
            {
                t = Cross(Abs(n.y) < 0.99f ? new Float3(0, 1, 0) : new Float3(1, 0, 0), n);
            }
            t = Normalize(t);
            Float3 b = Cross(n, t);
            Float3 color = s.BaseColor;
            Float3 layer = response;
            int mode = (int)(-profile.w);
            if (mode == 1)
            {
                layer = response * 0.92f + EvaluateCoat(n, v, l, 1.0f, roughness * 0.5f, 1.5f);
            }
            else if (mode == 2)
            {
                layer = response * 0.7f + EvaluateFabric(n, v, l, color, 1.0f, roughness);
            }
            else if (mode == 3)
            {
                layer = EvaluateAnisotropicGgx(n, t, b, v, l, f0, roughness, 0.8f)
                    + color * ((1.0f - metallic) * Saturate(Dot(n, l)) / 3.14159265f) * (1.0f - f0);
            }
            else if (mode == 4)
            {
                Float3 tr = EvaluateAbsorption(new Float3(1.0f) - color, profile.y);
                layer = EvaluateTransmission(n, v, l, tr) + EvaluateCoat(n, v, l, 1.0f, roughness, 1.5f);
            }
            else if (mode == 5)
            {
                Float3 film = EvaluateIridescence(f0, nDotV, 1.45f, profile.z);
                layer = EvaluateAnisotropicGgx(n, t, b, v, l, film, roughness, 0.0f)
                    + color * ((1.0f - metallic) * Saturate(Dot(n, l)) / 3.14159265f) * (1.0f - film);
            }
            else if (mode == 6)
            {
                layer = SkinResponse(n, v, l, color, new Float3(1.0f, 0.24f, 0.12f), 0.45f, 0.4f, 1.0f);
            }
            else if (mode == 7)
            {
                layer = EyeResponse(n, v, l, color, new Float3(1.0f), roughness);
            }
            else if (mode == 8)
            {
                layer = HairResponse(n, t, v, l, color, new Float3(0.5f), roughness);
            }
            else if (mode == 9)
            {
                layer = StylizedRamp(Dot(n, l), 0.3f, 0.025f, color * 0.12f, color);
                coverage -= profile.x * OutlineCoverage(n, v, 0.25f, 0.04f);
            }
            response = Lerp(response, layer, profile.x);
        }
        Float3 direct = response * frameConst.LightColor.xyz * frameConst.LightColor.w * shadowFactor;
        direct += EvaluateLocalLights(worldPos, n, v, s.BaseColor, metallic, roughness, objectIndex);
        direct += s.Emissive;
        Float3 diffuseIrr = EvaluateDiffuseIrradiance(worldPos, n, uv2, objectIndex);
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

        directColor = direct * coverage;
        indirectColor = (diffuseIndirect + specIndirect) * s.Occlusion * coverage;
    }
}
