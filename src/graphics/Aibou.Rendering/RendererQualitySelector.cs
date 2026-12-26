using Aibou.Rhi;

namespace Aibou.Rendering;

internal static class RendererQualitySelector
{
    internal static RendererQualitySelection Select(
        RendererOptions options,
        RhiDeviceCapabilities capabilities,
        bool hasRayTracingInterface,
        bool hasShaderCompiler)
    {
        RhiDeviceClassification device = capabilities.Classification;
        ulong budget = options.GpuMemoryBudgetBytes != 0
            ? options.GpuMemoryBudgetBytes
            : options.QualityPreset == RendererQualityPreset.None ? 0 : device.RecommendedGpuMemoryBudgetBytes;
        List<RendererFeatureSelection> decisions = [];
        Dictionary<string, string> reasons = new(StringComparer.Ordinal);

        if (options.QualityPreset != RendererQualityPreset.None &&
            options.MsaaSampleCount > capabilities.MaxTextureSampleCount)
        {
            uint previous = options.MsaaSampleCount;
            options.MsaaSampleCount = capabilities.MaxTextureSampleCount is 2 or 4 or 8
                ? capabilities.MaxTextureSampleCount
                : 1;
            reasons["MSAA"] = $"Reduced from {previous}x to {options.MsaaSampleCount}x to match device sample support.";
        }

        if ((options.EnableRayTracedShadows || options.EnableRayTracedReflections) &&
            (!capabilities.SupportsRayTracing || !hasRayTracingInterface || !hasShaderCompiler))
        {
            options.EnableRayTracedShadows = false;
            options.EnableRayTracedReflections = false;
            reasons["Ray tracing"] = "Disabled because the active RHI does not expose hardware ray tracing or a shader compiler.";
        }

        if (options.EnableDynamicLighting &&
            (!capabilities.ShaderTarget.IsHlsl || capabilities.BindlessTier < 1 ||
             !SupportsShaderModel66(capabilities) || !hasShaderCompiler))
        {
            options.EnableDynamicLighting = false;
            reasons["Dynamic lighting"] = "Disabled because dynamic lighting requires a shader compiler, HLSL Shader Model 6.6, and bindless resources.";
        }

        if (options.EnableClusteredLighting &&
            (!capabilities.ShaderTarget.IsHlsl || capabilities.ShaderModelMajor < 6))
        {
            options.EnableClusteredLighting = false;
            reasons["Clustered lighting"] = "Disabled because clustered compute lighting requires an HLSL Shader Model 6 device.";
        }

        if (options.EnableComputeSkinCache &&
            (capabilities.ShaderModelMajor < 6 || !hasShaderCompiler))
        {
            options.EnableComputeSkinCache = false;
            reasons["Compute skin cache"] = "Disabled because the compute skin cache requires Shader Model 6 and a shader compiler.";
        }

        if (options.EnableAtmosphere && !capabilities.ShaderTarget.IsHlsl)
        {
            options.EnableAtmosphere = false;
            reasons["Atmosphere"] = "Disabled because the active shader target has no atmosphere pass implementation.";
        }

        if (options.EnableHybridReflections &&
            (!capabilities.ShaderTarget.IsHlsl || capabilities.BindlessTier < 1 ||
             !SupportsShaderModel66(capabilities) || !hasShaderCompiler))
        {
            options.EnableHybridReflections = false;
            options.EnableSsr = true;
            reasons["Hybrid reflections"] = "Fell back to screen-space reflections because the hybrid path requires HLSL Shader Model 6.6, bindless resources, and a shader compiler.";
        }

        if (budget > 0)
        {
            while (EstimateMemory(options) > budget)
            {
                bool changed = false;
                foreach ((string name, Action downgrade) in GetBudgetDowngrades(options))
                {
                    if (reasons.ContainsKey(name) || !IsEnabled(options, name))
                    {
                        continue;
                    }

                    downgrade();
                    reasons[name] = $"Reduced to fit the estimated GPU memory budget of {budget:N0} bytes.";
                    changed = true;
                    break;
                }

                if (!changed)
                {
                    break;
                }
            }

            uint previousWidth = options.InternalWidth;
            uint previousHeight = options.InternalHeight;
            while (EstimateMemory(options) > budget &&
                   options.UseInternalResolution &&
                   options.InternalWidth > 320 && options.InternalHeight > 180)
            {
                options.InternalWidth = System.Math.Max(320u, options.InternalWidth * 3 / 4);
                options.InternalHeight = System.Math.Max(180u, options.InternalHeight * 3 / 4);
            }
            if (options.InternalWidth != previousWidth || options.InternalHeight != previousHeight)
            {
                reasons["Render resolution"] = "Reduced to 75% steps to fit the estimated GPU memory budget.";
            }
        }

        AddDecision(decisions, "Sky", options.EnableSky, reasons);
        AddDecision(decisions, "SSAO", options.EnableSsao, reasons);
        AddDecision(decisions, "Probe GI", options.EnableProbeGi, reasons);
        AddDecision(decisions, "SSR", options.EnableSsr || options.EnableHybridReflections, reasons);
        AddDecision(decisions, "Hybrid reflections", options.EnableHybridReflections, reasons);
        AddDecision(decisions, "TAA", options.EnableTaa, reasons);
        AddDecision(decisions, "Bloom", options.EnableBloom, reasons);
        AddDecision(decisions, "Ray tracing", options.EnableRayTracedShadows || options.EnableRayTracedReflections, reasons);
        AddDecision(decisions, "Dynamic lighting", options.EnableDynamicLighting, reasons);
        AddDecision(decisions, "Atmosphere", options.EnableAtmosphere, reasons);
        AddDecision(decisions, "Clustered lighting", options.EnableClusteredLighting, reasons);
        AddDecision(decisions, "Compute skin cache", options.EnableComputeSkinCache, reasons);
        AddDecision(decisions, "MSAA", options.MsaaSampleCount > 1, reasons);
        AddSettingDecision(decisions, "Shadow map", options.ShadowMapSize, "Shadow map resolution", reasons);
        AddSettingDecision(decisions, "Local shadow atlas", options.LocalShadowAtlasSize, "Local shadow atlas resolution", reasons);
        AddSettingDecision(decisions, "RSM", options.RsmSize, "RSM resolution", reasons);
        if (reasons.TryGetValue("Render resolution", out string? resolutionReason))
        {
            decisions.Add(new RendererFeatureSelection(
                $"Render resolution: {options.RenderWidth}x{options.RenderHeight}", true, resolutionReason));
        }

        return new RendererQualitySelection(
            options.QualityPreset, device, EstimateMemory(options), EstimateBandwidthPerFrame(options),
            budget, Array.AsReadOnly(decisions.ToArray()));
    }

    private static ulong EstimateBandwidthPerFrame(RendererOptions options)
    {
        ulong pixels = SaturatingMultiply(options.RenderWidth, options.RenderHeight);
        ulong bytesPerPixel = 48;
        if (options.EnableSsao)
        {
            bytesPerPixel += 8;
        }
        if (options.EnableProbeGi)
        {
            bytesPerPixel += 24;
        }
        if (options.EnableClusteredLighting)
        {
            bytesPerPixel += 16;
        }
        if (options.EnableDynamicLighting)
        {
            bytesPerPixel += 32;
        }
        if (options.EnableSsr || options.EnableHybridReflections)
        {
            bytesPerPixel += 32;
        }
        if (options.EnableTaa)
        {
            bytesPerPixel += 32;
        }
        if (options.EnableBloom)
        {
            bytesPerPixel += 24;
        }
        if (options.EnableAtmosphere)
        {
            bytesPerPixel += 24;
        }
        if (options.EnableRayTracedShadows)
        {
            bytesPerPixel += 16;
        }
        if (options.EnableRayTracedReflections)
        {
            bytesPerPixel += 32;
        }
        return SaturatingMultiply(SaturatingMultiply(pixels, bytesPerPixel), System.Math.Max(1u, options.MsaaSampleCount));
    }

    internal static ulong EstimateMemory(RendererOptions options)
    {
        ulong width = options.RenderWidth;
        ulong height = options.RenderHeight;
        ulong pixels = SaturatingMultiply(width, height);
        ulong samples = System.Math.Max(1u, options.MsaaSampleCount);
        ulong bytes = SaturatingMultiply(SaturatingMultiply(pixels, 20), samples);
        bytes = SaturatingAdd(bytes, SaturatingMultiply(SaturatingMultiply(options.ShadowMapSize, options.ShadowMapSize), 16));
        bytes = SaturatingAdd(bytes, SaturatingMultiply(SaturatingMultiply(options.LocalShadowAtlasSize, options.LocalShadowAtlasSize), 4));
        if (options.EnableProbeGi)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(SaturatingMultiply(options.RsmSize, options.RsmSize), 16));
        }

        ulong halfPixels = SaturatingMultiply(width / 2, height / 2);
        if (options.EnableSky)
        {
            bytes = SaturatingAdd(bytes, 32UL * 1024 * 1024);
        }
        if (options.EnableSsao)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(halfPixels, 8));
        }
        if (options.EnableProbeGi)
        {
            bytes = SaturatingAdd(bytes, 48UL * 1024 * 1024);
        }
        if (options.EnableSsr || options.EnableHybridReflections)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(pixels, 16));
        }
        if (options.EnableTaa)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(pixels, 16));
        }
        if (options.EnableBloom)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(pixels, 8) / 3);
        }
        if (options.EnableAtmosphere)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(pixels, 12));
        }
        if (options.EnableRayTracedShadows || options.EnableRayTracedReflections)
        {
            bytes = SaturatingAdd(bytes, 64UL * 1024 * 1024);
        }
        return bytes;
    }

    private static IEnumerable<(string Name, Action Disable)> GetBudgetDowngrades(RendererOptions o)
    {
        yield return ("Probe GI", () => o.EnableProbeGi = false);
        yield return ("Ray tracing", () =>
        {
            o.EnableRayTracedShadows = false;
            o.EnableRayTracedReflections = false;
        });
        yield return ("Atmosphere", () => o.EnableAtmosphere = false);
        yield return ("SSR", () =>
        {
            o.EnableSsr = false;
            o.EnableHybridReflections = false;
        });
        yield return ("Bloom", () => o.EnableBloom = false);
        yield return ("SSAO", () => o.EnableSsao = false);
        yield return ("TAA", () => o.EnableTaa = false);
        yield return ("Sky", () => o.EnableSky = false);
        yield return ("Dynamic lighting", () => o.EnableDynamicLighting = false);
        yield return ("Shadow map resolution", () => o.ShadowMapSize = 256);
        yield return ("Local shadow atlas resolution", () => o.LocalShadowAtlasSize = 512);
        yield return ("RSM resolution", () => o.RsmSize = 64);
    }

    private static bool IsEnabled(RendererOptions o, string name) => name switch
    {
        "Probe GI" => o.EnableProbeGi,
        "Ray tracing" => o.EnableRayTracedShadows || o.EnableRayTracedReflections,
        "Dynamic lighting" => o.EnableDynamicLighting,
        "Atmosphere" => o.EnableAtmosphere,
        "SSR" => o.EnableSsr || o.EnableHybridReflections,
        "Bloom" => o.EnableBloom,
        "SSAO" => o.EnableSsao,
        "TAA" => o.EnableTaa,
        "Sky" => o.EnableSky,
        "Shadow map resolution" => o.ShadowMapSize > 256,
        "Local shadow atlas resolution" => o.LocalShadowAtlasSize > 512,
        "RSM resolution" => o.RsmSize > 64,
        _ => false
    };

    private static ulong SaturatingMultiply(ulong left, ulong right) =>
        right != 0 && left > ulong.MaxValue / right ? ulong.MaxValue : left * right;

    private static ulong SaturatingAdd(ulong left, ulong right) =>
        ulong.MaxValue - left < right ? ulong.MaxValue : left + right;

    private static void AddDecision(
        List<RendererFeatureSelection> destination,
        string feature,
        bool enabled,
        Dictionary<string, string> reasons)
    {
        string reason = reasons.TryGetValue(feature, out string? selectedReason)
            ? selectedReason
            : enabled ? "Enabled by renderer options and available in the selected profile." : "Disabled by renderer options.";
        destination.Add(new RendererFeatureSelection(feature, enabled, reason));
    }

    private static void AddSettingDecision(
        List<RendererFeatureSelection> destination,
        string setting,
        uint value,
        string reasonKey,
        Dictionary<string, string> reasons)
    {
        if (reasons.TryGetValue(reasonKey, out string? reason))
        {
            destination.Add(new RendererFeatureSelection($"{setting}: {value}", true, reason));
        }
    }

    private static bool SupportsShaderModel66(RhiDeviceCapabilities caps) =>
        caps.ShaderModelMajor > 6 || caps.ShaderModelMajor == 6 && caps.ShaderModelMinor >= 6;
}
