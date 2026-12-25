using Aibou.Shaders;
using static Aibou.Rendering.Shaders.Modules.BindingsModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.BrdfModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.ClusterModule;
using static Aibou.Rendering.Shaders.Modules.Lighting.LocalShadowModule;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Rendering.Shaders.Modules.Lighting;

/// <summary>
/// Declares clustered and fallback point and spot light accumulation with optional spot-light shadow atlas lookup.
/// </summary>
[ShaderModule("Aibou/Lighting/LocalLights")]
internal static partial class LocalLightsModule
{
    /// <summary>The maximum number of local lights supported per frame.</summary>
    internal const uint MaxLocalLights = 1024u;

    /// <summary>The maximum number of light indices stored per cluster.</summary>
    internal const uint MaxLightsPerCluster = 128u;

    private static Float3 EvaluateSingleLocalLightPbr(LocalLightData light, Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator)
    {
        Float3 toLight = light.PositionAndRange.xyz - worldPos;
        float dist = Length(toLight);
        float range = Max(light.PositionAndRange.w, 0.001f);
        if (dist >= range)
        {
            return new Float3(0.0f);
        }

        Float3 lLoc = toLight / Max(dist, 0.0001f);
        float ratio = dist / range;
        float att = Saturate(1.0f - ratio * ratio);
        att = (att * att) / Max(dist * dist + 1.0f, 1.0f);
        if (light.DirectionAndType.w > 0.5f)
        {
            float spotCos = Dot(-lLoc, Normalize(light.DirectionAndType.xyz));
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x, spotCos);
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, lLoc, (int)(light.SpotAngles.z + 0.5f));
            }
        }

        Float3 radiance = light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att;
        Float3 response = useLightEvaluator
            ? EvaluatePbrLight(n, v, lLoc, baseColor, metallic, roughness)
            : EvaluateBrdf(n, v, lLoc, baseColor, metallic, roughness);
        return response * radiance;
    }

    private static Float3 EvaluateSingleLocalLightToon(LocalLightData light, Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony)
    {
        Float3 delta = light.PositionAndRange.xyz - worldPos;
        float dist = Length(delta);
        float range = Max(light.PositionAndRange.w, 0.001f);
        if (dist >= range)
        {
            return new Float3(0.0f);
        }

        Float3 l = delta / Max(dist, 0.0001f);
        float ratio = dist / range;
        float att = Saturate(1.0f - ratio * ratio);
        att = att * att / Max(dist * dist + 1.0f, 1.0f);
        if (light.DirectionAndType.w > 0.5f)
        {
            att *= Smoothstep(light.SpotAngles.y, light.SpotAngles.x,
                Dot(-l, Normalize(light.DirectionAndType.xyz)));
            if (att > 0.0f && light.SpotAngles.z >= 0.0f)
            {
                att *= SampleLocalSpotShadow(worldPos, n, l, (int)(light.SpotAngles.z + 0.5f));
            }
        }

        float feather = Max(1.0f - toony, 0.01f);
        float nDotL = Dot(n, l);
        float lit = Smoothstep(shift - feather, shift + feather, nDotL);
        return baseColor * lit *
            light.ColorAndIntensity.xyz * light.ColorAndIntensity.w * att / 3.14159265f;
    }

    /// <summary>
    /// Accumulates the point and spot light contributions with the shared GGX BRDF or the optional material light evaluator.
    /// </summary>
    /// <param name="worldPos">The world-space position of the shaded point.</param>
    /// <param name="n">The unit world-space normal.</param>
    /// <param name="v">The unit direction toward the viewer.</param>
    /// <param name="baseColor">The linear base color.</param>
    /// <param name="metallic">The metalness.</param>
    /// <param name="roughness">The perceptual roughness.</param>
    /// <returns>The accumulated reflected radiance.</returns>
    internal static Float3 EvaluateLocalLights(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness)
    {
        return EvaluateLocalLightsCore(worldPos, n, v, baseColor, metallic, roughness, true);
    }

    /// <summary>Accumulates local lights with the built-in BRDF for MToon compatibility.</summary>
    internal static Float3 EvaluateLocalLightsBrdf(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness)
    {
        return EvaluateLocalLightsCore(worldPos, n, v, baseColor, metallic, roughness, false);
    }

    private static Float3 EvaluateLocalLightsCore(Float3 worldPos, Float3 n, Float3 v, Float3 baseColor, float metallic, float roughness, bool useLightEvaluator)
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
                    accum += EvaluateSingleLocalLightPbr(localLights[li], worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator);
                }

                return accum;
            }
        }

        uint localCount = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < localCount; li++)
        {
            accum += EvaluateSingleLocalLightPbr(localLights[li], worldPos, n, v, baseColor, metallic, roughness, useLightEvaluator);
        }

        return accum;
    }

    /// <summary>Accumulates stepped diffuse point and spot lighting for toon materials.</summary>
    /// <param name="worldPos">The shaded point.</param>
    /// <param name="n">The surface normal.</param>
    /// <param name="baseColor">The lit albedo.</param>
    /// <param name="shift">The terminator shift.</param>
    /// <param name="toony">The terminator sharpness.</param>
    /// <returns>The accumulated local-light radiance.</returns>
    internal static Float3 EvaluateLocalLightsToon(Float3 worldPos, Float3 n, Float3 baseColor, float shift, float toony)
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
                    accum += EvaluateSingleLocalLightToon(localLights[li], worldPos, n, baseColor, shift, toony);
                }

                return accum;
            }
        }

        uint countAll = Min((uint)frameConst.LocalLightCounts.x, MaxLocalLights);
        for (uint li = 0u; li < countAll; li++)
        {
            accum += EvaluateSingleLocalLightToon(localLights[li], worldPos, n, baseColor, shift, toony);
        }

        return accum;
    }
}
