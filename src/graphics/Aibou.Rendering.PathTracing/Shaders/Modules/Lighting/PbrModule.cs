using Aibou.Shaders;
using static Aibou.Rendering.PathTracing.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.CharacterLobes;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.PrincipledLobes;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.WaterOptics;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.IblModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.LocalLightsModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.Lighting.ProbeGiModule;
using static Aibou.Rendering.PathTracing.Shaders.Modules.SurfaceModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.PathTracing.Shaders.Modules.Lighting;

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
    /// Only receivers that explicitly opt in (<c>(objectData[objectIndex].MotionHistoryPadding2 &amp; 1u) != 0u</c>)
    /// sample <c>bakedLightmapTex</c> and replace sky SH9/probe GI (preventing double counting), while unmapped
    /// or animated receivers with default UV2 <c>(0, 0)</c> preserve ProbeGi + Sky SH9 without leaking lightmap texels.
    /// </summary>
    internal static Float3 EvaluateReceiverIrradiance(Float3 worldPos, Float3 n, Float2 uv2, uint objectIndex)
    {
        Float3 diffuseIrr = EvaluateDiffuseIrradiance(worldPos, n);
        if ((lightingConst.TexIndices.w & 16u) != 0u &&
            (objectData[objectIndex].MotionHistoryPadding2 & 1u) != 0u)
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
    /// <param name="uv">Primary UV coordinates for physical layer masks.</param>
    /// <param name="uv2">Normalized secondary UV coordinates used for baked lightmap sampling.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="l">The unit direction toward the directional light.</param>
    /// <param name="shadowFactor">The directional light visibility.</param>
    /// <param name="directColor">When this method returns, contains the direct and emitted radiance.</param>
    /// <param name="indirectColor">When this method returns, contains the indirect radiance.</param>
    internal static void ShadePbrSurface(SurfaceOutput s, Float3 worldPos, Float3 tangent, Float2 uv, Float2 uv2, uint objectIndex, Float3 v, Float3 l, float shadowFactor, out Float3 directColor, out Float3 indirectColor)
    {
        Float3 n = Normalize(s.Normal);
        float nDotV = Max(Dot(n, v), 0.001f);
        float metallic = Saturate(s.Metallic);
        float roughness = Clamp(s.Roughness, 0.04f, 1.0f);
        Float3 f0 = Lerp(new Float3(0.04f), s.BaseColor, metallic);
        Float3 response = new Float3(0.0f);
        if (ShaderDefines.IsDefined("AIBOU_STANDARD_PBR"))
        {
            if (ShaderDefines.IsDefined("AIBOU_DEFERRED"))
            {
                if (!ShaderDefines.IsDefined("AIBOU_LIGHT_EVALUATOR"))
                {
                    if (!ShaderDefines.IsDefined("AIBOU_SURFACE_LIGHTING"))
                    {
                        directColor = new Float3(0.0f);
                        indirectColor = new Float3(0.0f);
                        return;
                    }
                }
            }

            response = EvaluatePbrLight(n, v, l, s.BaseColor, metallic, roughness);
            directColor = response * (frameConst.LightColor.xyz * frameConst.LightColor.w) * shadowFactor;
            indirectColor = new Float3(0.0f);
            if (!ShaderDefines.IsDefined("AIBOU_SUNLIGHT_ONLY"))
            {
                directColor += EvaluateLocalLights(worldPos, n, v, s.BaseColor, metallic, roughness, objectIndex);
                directColor += s.Emissive;
                Float3 irradiance = EvaluateReceiverIrradiance(worldPos, n, uv2, objectIndex);
                Float3 kD = (1.0f - f0) * (1.0f - metallic);
                Float3 indirect = kD * (s.BaseColor / 3.14159265f) * irradiance;
                if ((lightingConst.TexIndices.w & 2u) != 0u && lightingConst.TexIndices.y != InvalidTextureIndex)
                {
                    Float3 env = SampleIblAtlas(Reflect(-v, n), roughness) * lightingConst.SkyParams.y;
                    Float2 split = EnvBrdfApprox(roughness, nDotV);
                    indirect += env * (f0 * split.x + split.y);
                }
                indirectColor = indirect * s.Occlusion;
            }
        }
        else
        {
            response = EvaluatePbrLight(n, v, l, s.BaseColor, metallic, roughness);
            ShadeExtendedPbr(s, worldPos, tangent, uv, uv2, objectIndex, v, l, shadowFactor,
                n, nDotV, metallic, roughness, f0, response, out directColor, out indirectColor);
        }
    }

    private static void ShadeExtendedPbr(SurfaceOutput s, Float3 worldPos, Float3 tangent, Float2 uv, Float2 uv2,
        uint objectIndex, Float3 v, Float3 l, float shadowFactor, Float3 n, float nDotV, float metallic,
        float roughness, Float3 f0, Float3 response, out Float3 directColor, out Float3 indirectColor)
    {
        uint extra = objectData[objectIndex].ExtraIndex;
        Float4 profile = extra != 0u ? LoadToonSubsurfaceProfile(extra) : new Float4(0.0f);
        if (profile.w == -10.0f)
        {
            float seconds = frameConst.LocalLightCounts.z * profile.z;
            Float3 wave = WaterNormal(worldPos.xz, frameConst.FogParams.zw, seconds, profile.x);
            Float3 solar = frameConst.LightColor.xyz * frameConst.LightColor.w * shadowFactor;
            if (profile.y > 0.0f)
            {
                Float4 shore = objectData[objectIndex].MaterialCustom[0];
                Float3 foam = objectData[objectIndex].MaterialCustom[1].xyz;
                float path = WaterPath(uv.x, uv2, wave, v);
                Float3 body = WaterTransmission(shore.xyz, s.BaseColor, path, profile.y);
                bool hasIbl = (lightingConst.TexIndices.w & 2u) != 0u && lightingConst.TexIndices.y != InvalidTextureIndex;
                Float3 reflection = new Float3(0.0f);
                if (hasIbl)
                {
                    reflection = SampleIblAtlas(Reflect(-v, wave), roughness) * lightingConst.SkyParams.y;
                }
                Float3 water = WaterReflection(wave, v, l, solar, body, roughness, reflection, hasIbl);
                directColor = Lerp(water, foam, WaterFoam(uv.x, shore.w)) + s.Emissive;
            }
            else
            {
                directColor = WaterResponse(wave, v, l, solar, s.BaseColor, roughness) + s.Emissive;
            }
            indirectColor = new Float3(0.0f);
            return;
        }
        float coverage = 1.0f;
        Float4 charParams = extra != 0u ? LoadToonShadingParams(extra) : new Float4(0.0f);
        float rimBoost = charParams.x;
        float backlightBoost = charParams.y;
        float indirectScale = charParams.z > 0.0f ? charParams.z : 1.0f;
        int mode = profile.w < 0.0f ? (int)(-profile.w) : 0;
        Float4 subColor = LoadToonSubsurfaceColor(extra);
        Float4 subParams = LoadToonSubsurfaceParams(extra);
        Float4 depthRim = LoadDepthRimParams(extra);
        Float4 layerMask = new Float4(1.0f);
        if (mode == 11 && profile.x > 0.0f)
        {
            layerMask = Saturate(AibouSampleCustom0Texture(uv));
            response = LayeredResponse(n, tangent, v, l, s.BaseColor, metallic, roughness, profile,
                subColor, subParams, depthRim, LoadFaceLightDirection(extra), layerMask, response);
        }
        else if (profile.w < 0.0f && profile.x > 0.0f)
        {
            Float3 t = tangent - n * Dot(n, tangent);
            if (Dot(t, t) < 1e-6f)
            {
                t = Cross(Abs(n.y) < 0.99f ? new Float3(0.0f, 1.0f, 0.0f) : new Float3(1.0f, 0.0f, 0.0f), n);
            }
            t = Normalize(t);
            Float3 b = Cross(n, t);
            response = EvaluateCharacterOrPrincipledResponse(
                n, t, b, v, l, s.BaseColor, metallic, roughness,
                profile, subColor, subParams, depthRim, backlightBoost, response);
            if (mode == 9)
            {
                coverage -= profile.x * OutlineCoverage(n, v, 0.25f, 0.04f);
            }
        }
        Float3 sunRadiance = frameConst.LightColor.xyz * frameConst.LightColor.w;
        Float3 direct = response * sunRadiance * shadowFactor;
        if (extra != 0u)
        {
            direct += EvaluateCharacterLightControlsDirect(
                n, v, l, sunRadiance, s.BaseColor,
                LoadHairSpecColor(extra).xyz, rimBoost, shadowFactor,
                LoadShadowTint(extra));
        }
        if (ShaderDefines.IsDefined("AIBOU_SUNLIGHT_ONLY"))
        {
            directColor = direct * coverage;
            indirectColor = new Float3(0.0f);
            return;
        }
        direct += EvaluateLocalLightsCharacter(worldPos, n, tangent, v, s.BaseColor, metallic, roughness, layerMask, objectIndex);
        direct += s.Emissive;
        Float3 diffuseIrr = EvaluateReceiverIrradiance(worldPos, n, uv2, objectIndex);
        Float3 kDIndirect = (1.0f - f0) * (1.0f - metallic);
        Float3 diffuseIndirect = kDIndirect * (s.BaseColor / 3.14159265f) * diffuseIrr;
        Float3 specIndirect = new Float3(0.0f);
        if ((lightingConst.TexIndices.w & 2u) != 0u && lightingConst.TexIndices.y != InvalidTextureIndex)
        {
            Float3 r = Reflect(-v, n);
            if (mode == 6 && profile.x > 0.0f)
            {
                // Skin dual-lobe indirect specular + warm subsurface indirect tint.
                float f0Skin = 0.028f;
                float w2 = Saturate(subParams.y);
                float r2 = subParams.x > 0.0f ? subParams.x : 0.7f;
                Float3 env1 = SampleIblAtlas(r, roughness) * lightingConst.SkyParams.y;
                Float3 env2 = SampleIblAtlas(r, r2) * lightingConst.SkyParams.y;
                Float2 brdf1 = EnvBrdfApprox(roughness, nDotV);
                Float2 brdf2 = EnvBrdfApprox(r2, nDotV);
                Float3 skinSpec = env1 * ((1.0f - w2) * (f0Skin * brdf1.x + brdf1.y))
                    + env2 * (w2 * (f0Skin * brdf2.x + brdf2.y));
                Float3 stdSpec = env1 * (f0 * brdf1.x + brdf1.y);
                specIndirect = Lerp(stdSpec, skinSpec, Saturate(profile.x));
                Float3 scatterTint = Dot(subColor.xyz, subColor.xyz) > 1e-6f ? subColor.xyz : new Float3(1.0f, 0.24f, 0.12f);
                diffuseIndirect *= Lerp(new Float3(1.0f), Lerp(new Float3(1.0f), scatterTint, 0.18f * Saturate(subColor.w)), Saturate(profile.x));
            }
            else if (mode == 7 && profile.x > 0.0f)
            {
                // Wet corneal IBL reflection driven by cornea IOR and roughness.
                float ior = subColor.w > 0.5f ? subColor.w : 1.376f;
                float f0Sqrt = (ior - 1.0f) / (ior + 1.0f);
                float f0Cornea = f0Sqrt * f0Sqrt;
                float cRough = subParams.z > 0.0f ? Clamp(subParams.z, 0.02f, 0.5f) : roughness;
                Float3 env = SampleIblAtlas(r, cRough) * lightingConst.SkyParams.y;
                Float2 brdf = EnvBrdfApprox(cRough, nDotV);
                specIndirect = env * (f0Cornea * brdf.x + brdf.y);
                float limbus = 1.0f - Saturate(subParams.y) * Pow(1.0f - nDotV, 2.5f);
                diffuseIndirect *= Lerp(1.0f, limbus, Saturate(profile.x));
            }
            else if (mode == 8 && profile.x > 0.0f)
            {
                // Hair indirect attenuation from clump self-shadowing + cuticle sheen.
                float hairRough = subParams.z > 0.0f ? subParams.z : roughness;
                Float3 env = SampleIblAtlas(r, hairRough) * lightingConst.SkyParams.y;
                Float2 brdf = EnvBrdfApprox(hairRough, nDotV);
                float selfOcc = 1.0f - Saturate(subParams.y) * 0.35f;
                specIndirect = env * (0.0465f * brdf.x + brdf.y) * selfOcc;
                diffuseIndirect *= selfOcc;
            }
            else
            {
                Float3 specEnv = SampleIblAtlas(r, roughness) * lightingConst.SkyParams.y;
                Float2 brdf = EnvBrdfApprox(roughness, nDotV);
                specIndirect = specEnv * (f0 * brdf.x + brdf.y);
                if (mode == 2 && profile.x > 0.0f)
                {
                    Float3 sheenColor = Dot(subColor.xyz, subColor.xyz) > 1e-6f ? subColor.xyz : s.BaseColor;
                    specIndirect += specEnv * sheenColor * (Pow(1.0f - nDotV, 4.0f) * 0.25f * Saturate(profile.x));
                }
            }
        }

        if (mode == 11 && profile.x > 0.0f)
        {
            float coatWeight = subParams.x * layerMask.x;
            float sheenWeight = depthRim.w * layerMask.y;
            float transmission = depthRim.y * layerMask.z;
            float filmWeight = depthRim.z * layerMask.w;
            Float4 sheen = LoadFaceLightDirection(extra);
            Float3 filmF0 = FilmReflectance(f0, nDotV, subColor.w, profile.z, filmWeight);
            Float3 sheetIrr = diffuseIrr * s.BaseColor * (1.0f - transmission);
            if (transmission > 0.0f)
            {
                sheetIrr += EvaluateDiffuseIrradiance(worldPos, -n) * EvaluateAbsorption(subColor.xyz, profile.y) * transmission;
            }
            Float3 substrate = sheetIrr * (1.0f - filmF0) * ((1.0f - metallic) / 3.14159265f);
            Float3 coatSpec = new Float3(0.0f);
            if ((lightingConst.TexIndices.w & 2u) != 0u && lightingConst.TexIndices.y != InvalidTextureIndex)
            {
                Float3 axis = BrushingAxis(n, tangent, depthRim.x);
                Float3 grain = subParams.w < 0.0f ? axis : Cross(n, axis);
                Float3 projected = v - grain * Dot(v, grain);
                Float3 bent = Dot(projected, projected) > 1e-6f ? Normalize(projected) : n;
                Float3 specNormal = Normalize(Lerp(n, bent, Abs(subParams.w) * roughness * 0.6f));
                Float3 env = SampleIblAtlas(Reflect(-v, specNormal), roughness) * lightingConst.SkyParams.y;
                Float2 split = EnvBrdfApprox(roughness, nDotV);
                substrate += env * (filmF0 * split.x + split.y);
                if (coatWeight > 0.0f)
                {
                    Float2 coatSplit = EnvBrdfApprox(subParams.y, nDotV);
                    coatSpec = SampleIblAtlas(Reflect(-v, n), subParams.y) * lightingConst.SkyParams.y *
                        (coatWeight * (CoatReflectance(subParams.z, 1.0f) * coatSplit.x + coatSplit.y));
                }
            }
            float sheenLoss = sheenWeight * (0.08f + 0.42f * Pow(1.0f - Saturate(nDotV), 4.0f));
            Float3 cloth = Lerp(substrate, diffuseIrr * sheen.xyz * ((0.5f + 0.5f * sheen.w) / 3.14159265f), sheenLoss);
            float coatPass = 1.0f - coatWeight * CoatReflectance(subParams.z, nDotV);
            diffuseIndirect = Lerp(diffuseIndirect + specIndirect, cloth * (coatPass * coatPass) + coatSpec, profile.x);
            specIndirect = new Float3(0.0f);
        }

        directColor = direct * coverage;
        indirectColor = (diffuseIndirect + specIndirect) * (s.Occlusion * coverage * indirectScale);
    }
}
