using System.Globalization;
using System.Collections.ObjectModel;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering;

/// <summary>Canonicalizes renderer settings that select shader requests or pass permutations.</summary>
public static class RendererShaderConfiguration
{
    /// <summary>
    /// Returns stable, invariant-culture values for renderer options that affect shader archive coverage.
    /// The returned keys are part of the shader archive metadata contract.
    /// </summary>
    public static IReadOnlyDictionary<string, string> GetCookRelevantOptions(RendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Dictionary<string, string> values = new(StringComparer.Ordinal)
        {
            ["useDefault3DPasses"] = Bool(options.UseDefault3DPasses),
            ["includeBuiltInShaders"] = Bool(options.IncludeBuiltInShaders),
            ["msaaSampleCount"] = Number(options.MsaaSampleCount),
            ["enableComputeSkinCache"] = Bool(options.EnableComputeSkinCache),
            ["enableSky"] = Bool(options.EnableSky),
            ["maxShadowedSpotLights"] = Number(options.MaxShadowedSpotLights),
            ["enableProbeGi"] = Bool(options.EnableProbeGi),
            ["enableHairShadow"] = Bool(options.EnableHairShadow),
            ["enableDepthPrePass"] = Bool(options.EnableDepthPrePass),
            ["enableSsao"] = Bool(options.EnableSsao),
            ["enableRayTracedShadows"] = Bool(options.EnableRayTracedShadows),
            ["enableRayTracedReflections"] = Bool(options.EnableRayTracedReflections),
            ["enableSsr"] = Bool(options.EnableSsr),
            ["enableTaa"] = Bool(options.EnableTaa),
            ["enableDepthOfField"] = Bool(options.EnableDepthOfField),
            ["enableMotionBlur"] = Bool(options.EnableMotionBlur),
            ["enableBloom"] = Bool(options.EnableBloom),
            ["enableRetroPost"] = Bool(options.EnableRetroPost),
            ["useFxaaPass"] = Bool(options.UseFxaaPass),
            ["useSmaaPass"] = Bool(options.UseSmaaPass),
            ["useInternalResolution"] = Bool(options.UseInternalResolution)
        };
        if (options.Strategy == RenderStrategy.Deferred)
        {
            values["strategy"] = nameof(RenderStrategy.Deferred);
        }
        if (options.EnableHybridReflections)
        {
            values["enableHybridReflections"] = "true";
            values["hybridReflectionRayQueries"] = Bool(options.HybridReflectionRayQueries);
        }
        if (options.MaxShadowedPointLights > 0)
        {
            values["maxShadowedPointLights"] = Number(options.MaxShadowedPointLights);
        }
        if (options.MaxShadowedAreaLights > 0)
        {
            values["maxShadowedAreaLights"] = Number(options.MaxShadowedAreaLights);
        }
        if (options.LocalShadowSlotBudget != ClusterMath.MaxLocalShadowSlots)
        {
            values["localShadowSlotBudget"] = Number(options.LocalShadowSlotBudget);
        }
        if (options.EnableRayQueries)
        {
            values["enableRayQueries"] = Bool(true);
        }
        if (options.EnablePathTracing)
        {
            values["enablePathTracing"] = Bool(true);
        }
        if (options.EnableDynamicLighting)
        {
            values["enableDynamicLighting"] = Bool(true);
            if (options.HybridLighting is not null)
            {
                values["hybridLighting"] = Bool(true);
            }
        }
        if (options.EnableAtmosphere)
        {
            values["enableAtmosphere"] = Bool(true);
        }

        return new ReadOnlyDictionary<string, string>(values);
    }

    private static string Bool(bool value) => value ? "true" : "false";
    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Number(uint value) => value.ToString(CultureInfo.InvariantCulture);
}
