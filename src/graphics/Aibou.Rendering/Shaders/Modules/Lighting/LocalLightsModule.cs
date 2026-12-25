using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.ClusterModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalShadowModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares clustered and fallback point, spot, and area light accumulation with optional local-light shadows.
/// </summary>
[ShaderModule("Aibou/Lighting/LocalLights")]
internal static partial class LocalLightsModule
{
    /// <summary>The maximum number of local lights supported per frame.</summary>
    internal const uint MaxLocalLights = 1024u;

    /// <summary>The maximum number of light indices stored per cluster.</summary>
    internal const uint MaxLightsPerCluster = 128u;

    private static bool IsSpotLight(LocalLightData light)
    {
        float type = light.DirectionAndType.w;
        return type == 1.0f || type == 3.0f || type == 5.0f;
    }

    private static bool IsAreaLight(LocalLightData light)
    {
        float type = light.DirectionAndType.w;
        return type == 6.0f || type == 7.0f;
    }

    private static float EvaluateLocalAttenuation(LocalLightData light, float dist)
    {
        float range = Max(light.PositionAndRange.w, 0.001f);
        if (dist >= range)
        {
            return 0.0f;
        }

        float type = light.DirectionAndType.w;
        if (type >= 2.0f)
        {
            float sourceRadius = type == 2.0f || type == 4.0f
                ? light.DirectionAndType.x
                : light.SpotAngles.w;
            float effectiveDistance = Max(dist, sourceRadius);
            float attenuation = 1.0f / (effectiveDistance * effectiveDistance);
            if (type >= 4.0f)
            {
                float ratio = dist / range;
                float fade = Saturate(1.0f - ratio * ratio);
                attenuation *= fade * fade;
            }

            return attenuation;
        }

        float legacyRatio = dist / range;
        float legacyFade = Saturate(1.0f - legacyRatio * legacyRatio);
        return (legacyFade * legacyFade) / Max(dist * dist + 1.0f, 1.0f);
    }

    private static Float3 EvaluateAreaLightPbrSample(LocalLightData light, Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator)
    {
        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 l = toLight / Max(dist, 0.0001f);
        float emitterFacing = Dot(Normalize(light.DirectionAndType.xyz), -l);
        att *= light.DirectionAndType.w == 7.0f ? Abs(emitterFacing) : Max(emitterFacing, 0.0f);
        Float3 response = useLightEvaluator
            ? EvaluatePbrLight(n, v, l, baseColor, metallic, roughness)
            : EvaluateBrdf(n, v, l, baseColor, metallic, roughness);
        return response * light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att;
    }

    private static Float3 EvaluateAreaLightToonSample(LocalLightData light, Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony)
    {
        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 l = toLight / Max(dist, 0.0001f);
        float emitterFacing = Dot(Normalize(light.DirectionAndType.xyz), -l);
        att *= light.DirectionAndType.w == 7.0f ? Abs(emitterFacing) : Max(emitterFacing, 0.0f);
        float feather = Max(1.0f - toony, 0.01f);
        float nDotL = Dot(n, l);
        float lit = Smoothstep(shift - feather, shift + feather, nDotL);
        return baseColor * lit * light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att / 3.14159265f;
    }

    private static Float3 EvaluateSingleLocalLightPbr(LocalLightData light, Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator, uint objectIndex)
    {
        if (!LightLinkModule.ReceivesLocalLight(light.Controls.x) &&
            !LightLinkModule.LightMasksIntersect(light.Controls.x, objectIndex))
        {
            return new Float3(0.0f);
        }

        if (light.ColorAndIntensity.w <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        if (IsAreaLight(light))
        {
            if (light.Controls.w == 1.0f)
            {
                if (!useLightEvaluator)
                {
                    return RectangleLtcModule.EvaluateRectangleLtc(light, worldPos, n, v, baseColor, metallic, roughness);
                }

                if (ShaderDefines.IsDefined("AIBOU_LIGHT_EVALUATOR"))
                {
                    return EvaluateAreaLightPbrSample(light, worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator);
                }

                return RectangleLtcModule.EvaluateRectangleLtc(light, worldPos, n, v, baseColor, metallic, roughness);
            }

            return EvaluateAreaLightPbrSample(light, worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator);
        }

        Float3 lLoc = toLight / Max(dist, 0.0001f);
        if (IsSpotLight(light))
        {
            float spotCos = Dot(-lLoc, Normalize(light.DirectionAndType.xyz));
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
            }
        }
        else if (!IsAreaLight(light) && light.SpotAngles.z >= 0.0f)
        {
            att *= SampleLocalPointShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
        }

        Float3 radiance = light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att *
            LightProfileModule.SampleLightProfile(light, lLoc);
        Float3 response = useLightEvaluator
            ? EvaluatePbrLight(n, v, lLoc, baseColor, metallic, roughness)
            : EvaluateBrdf(n, v, lLoc, baseColor, metallic, roughness);
        return response * radiance;
    }

    private static Float3 EvaluateSingleLocalLightToon(LocalLightData light, Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony, uint objectIndex)
    {
        if (!LightLinkModule.ReceivesLocalLight(light.Controls.x) &&
            !LightLinkModule.LightMasksIntersect(light.Controls.x, objectIndex))
        {
            return new Float3(0.0f);
        }

        if (light.ColorAndIntensity.w <= 0.0f)
        {
            return new Float3(0.0f);
        }

        Float3 delta = light.PositionAndRange.xyz - worldPos;
        float dist = Length(delta);
        float att = EvaluateLocalAttenuation(light, dist);
        if (att <= 0.0f)
        {
            return new Float3(0.0f);
        }

        if (IsAreaLight(light))
        {
            return EvaluateAreaLightToonSample(light, worldPos, n, baseColor, shift, toony);
        }

        Float3 l = delta / Max(dist, 0.0001f);
        if (IsSpotLight(light))
        {
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x,
                Dot(-l, Normalize(light.DirectionAndType.xyz)));
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, l, (int)(light.SpotAngles.z + 0.5f));
            }
        }
        else if (!IsAreaLight(light) && light.SpotAngles.z >= 0.0f)
        {
            att *= SampleLocalPointShadow(worldPos, n, l, (int)(light.SpotAngles.z + 0.5f));
        }

        float feather = Max(1.0f - toony, 0.01f);
        float nDotL = Dot(n, l);
        float lit = Smoothstep(shift - feather, shift + feather, nDotL);
        return baseColor * lit *
            light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att *
            LightProfileModule.SampleLightProfile(light, l) / 3.14159265f;
    }

    /// <summary>
    /// Accumulates local-light contributions with the shared GGX BRDF or the optional material light evaluator.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="baseColor">The linear base color.</param>
    /// <param name="metallic">The metalness.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <returns>The accumulated reflected radiance.</returns>
    internal static Float3 EvaluateLocalLights(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, uint objectIndex)
    {
        return EvaluateLocalLightsCore(worldPos, n, v, baseColor, metallic, roughness, true, objectIndex);
    }

    /// <summary>Accumulates local lights with the built-in BRDF for MToon compatibility.</summary>
    internal static Float3 EvaluateLocalLightsBrdf(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, uint objectIndex)
    {
        return EvaluateLocalLightsCore(worldPos, n, v, baseColor, metallic, roughness, false, objectIndex);
    }

    private static Float3 EvaluateLocalLightsCore(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator, uint objectIndex)
    {
        if (lightingConst.ClusterBuffers.x == InvalidTextureIndex)
        {
            return new Float3(0.0f);
        }

        Float3 accum = new Float3(0.0f);
        if (frameConst.FrameOptions.x > 0.5f &&
            lightingConst.ClusterBuffers.y != InvalidTextureIndex &&
            lightingConst.ClusterBuffers.z != InvalidTextureIndex)
        {
            uint ci = ComputeClusterIndex(worldPos);
            UInt2 grid = lightGrid[ci];
            if (grid.y <= MaxLightsPerCluster)
            {
                for (uint i = 0u; i < grid.y; i++)
                {
                    uint li = lightIndexList[grid.x + i];
                    accum += EvaluateSingleLocalLightPbr(localLights[li], worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator, objectIndex);
                }

                return accum;
            }
        }

        uint localCount = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < localCount; li++)
        {
            accum += EvaluateSingleLocalLightPbr(localLights[li], worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator, objectIndex);
        }

        return accum;
    }

    /// <summary>Accumulates stepped diffuse local lighting for toon materials.</summary>
    /// <param name="worldPos">The shaded point.</param>
    /// <param name="n">The surface normal.</param>
    /// <param name="baseColor">The lit albedo.</param>
    /// <param name="shift">The terminator shift.</param>
    /// <param name="toony">The terminator sharpness.</param>
    /// <param name="objectIndex">The receiver's object-buffer index for local-light linking.</param>
    /// <returns>The accumulated local-light radiance.</returns>
    internal static Float3 EvaluateLocalLightsToon(Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony, uint objectIndex)
    {
        if (lightingConst.ClusterBuffers.x == InvalidTextureIndex)
        {
            return new Float3(0.0f);
        }

        Float3 accum = new Float3(0.0f);
        if (frameConst.FrameOptions.x > 0.5f &&
            lightingConst.ClusterBuffers.y != InvalidTextureIndex &&
            lightingConst.ClusterBuffers.z != InvalidTextureIndex)
        {
            uint ci = ComputeClusterIndex(worldPos);
            UInt2 grid = lightGrid[ci];
            if (grid.y <= MaxLightsPerCluster)
            {
                for (uint i = 0u; i < grid.y; i++)
                {
                    uint li = lightIndexList[grid.x + i];
                    accum += EvaluateSingleLocalLightToon(localLights[li], worldPos, n, baseColor, shift, toony, objectIndex);
                }

                return accum;
            }
        }

        uint countAll = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < countAll; li++)
        {
            accum += EvaluateSingleLocalLightToon(localLights[li], worldPos, n, baseColor, shift, toony, objectIndex);
        }

        return accum;
    }
}
