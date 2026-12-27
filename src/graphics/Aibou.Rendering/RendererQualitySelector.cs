using Aibou.RHI;

namespace Aibou.Rendering;

internal static class RendererQualitySelector
{
    private const uint MinimumRenderWidth = 320;
    private const uint MinimumRenderHeight = 180;

    internal static RendererQualitySelection Select(
        RendererOptions options,
        RHIDeviceCapabilities capabilities,
        bool hasRayTracingInterface,
        bool hasShaderCompiler)
    {
        RHIDeviceClassification device = capabilities.Classification;
        string presetReason = "The profile was selected explicitly.";
        if (options.QualityPreset == RendererQualityPreset.Automatic)
        {
            RendererQualityPreset selected = device.DeviceClass switch
            {
                RHIDeviceClass.Discrete or RHIDeviceClass.HighPerformance => RendererQualityPreset.Desktop,
                _ => RendererQualityPreset.Mobile
            };
            presetReason = selected == RendererQualityPreset.Desktop
                ? $"Selected desktop quality because the effective device class is {device.DeviceClass}."
                : $"Selected conservative mobile quality because the effective device class is {device.DeviceClass}.";
            if (selected == RendererQualityPreset.Desktop)
            {
                options.UseDesktopQuality();
            }
            else
            {
                options.UseMobileQuality();
            }
        }
        else if (options.QualityPreset == RendererQualityPreset.None)
        {
            presetReason = "No quality profile was opted in.";
        }

        ulong budget = options.GpuMemoryBudgetBytes != 0
            ? options.GpuMemoryBudgetBytes
            : options.QualityPreset == RendererQualityPreset.None ? 0 : device.RecommendedGpuMemoryBudgetBytes;
        ulong bandwidthBudget = options.GpuBandwidthBudgetBytesPerSecond != 0
            ? options.GpuBandwidthBudgetBytesPerSecond
            : options.QualityPreset == RendererQualityPreset.None || device.EstimatedMemoryBandwidthBytesPerSecond == 0
                ? 0
                : device.EstimatedMemoryBandwidthBytesPerSecond * 3 / 4;
        List<RendererFeatureSelection> decisions = [];
        Dictionary<string, string> reasons = new(StringComparer.Ordinal);
        if (options.Strategy == RenderStrategy.Deferred)
        {
            if (!capabilities.ShaderTarget.IsHlsl || !hasShaderCompiler || options.MsaaSampleCount != 1 ||
                capabilities.MaxColorAttachments < Shaders.PipelineVariantCache.GBufferFormats.Length)
            {
                throw new NotSupportedException("Deferred lighting requires HLSL, a compiler, seven color targets and single-sample rendering.");
            }
            decisions.Add(new RendererFeatureSelection("Deferred lighting", true,
                "Opaque standard PBR sun, clustered local lights, IBL and probe irradiance are evaluated from the G-buffer; specialty materials and transparency remain forward shaded."));
        }
        else if (options.Strategy == RenderStrategy.Forward)
        {
            reasons["SSR"] = reasons["Hybrid reflections"] = reasons["Ray tracing"] = reasons["Dynamic lighting"] =
                "Disabled by the Forward lighting strategy.";
        }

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

        while ((budget > 0 && EstimateMemory(options) > budget) ||
               (bandwidthBudget > 0 && EstimateBandwidthPerSecond(options) > bandwidthBudget))
        {
            bool memoryExceeded = budget > 0 && EstimateMemory(options) > budget;
            bool bandwidthExceeded = bandwidthBudget > 0 && EstimateBandwidthPerSecond(options) > bandwidthBudget;
            bool changed = false;
            foreach ((string name, Action downgrade) in GetBudgetDowngrades(options))
            {
                if (reasons.ContainsKey(name) || !IsEnabled(options, name) ||
                    (!memoryExceeded && name is "Sky" or "Shadow map resolution" or "Local shadow atlas resolution" or "RSM resolution"))
                {
                    continue;
                }

                downgrade();
                reasons[name] = memoryExceeded && bandwidthExceeded
                    ? "Reduced to fit the active GPU-memory and bandwidth budgets."
                    : memoryExceeded
                        ? $"Reduced to fit the estimated GPU-memory budget of {budget:N0} bytes."
                        : $"Reduced to fit the estimated bandwidth budget of {bandwidthBudget:N0} bytes per second.";
                changed = true;
                break;
            }

            if (changed)
            {
                continue;
            }

            uint previousWidth = options.RenderWidth;
            uint previousHeight = options.RenderHeight;
            if (previousWidth <= MinimumRenderWidth || previousHeight <= MinimumRenderHeight)
            {
                break;
            }
            double scale = System.Math.Max(0.75, System.Math.Max(
                (double)MinimumRenderWidth / previousWidth, (double)MinimumRenderHeight / previousHeight));
            uint nextWidth = (uint)System.Math.Round(previousWidth * scale);
            uint nextHeight = (uint)System.Math.Round(previousHeight * scale);
            if (nextWidth >= previousWidth || nextHeight >= previousHeight)
            {
                break;
            }
            options.InternalWidth = nextWidth;
            options.InternalHeight = nextHeight;
            reasons["Render resolution"] = "Reduced in 75% steps from the configured output resolution to fit active GPU budgets.";
        }

        ulong estimatedMemory = EstimateMemory(options);
        ulong estimatedBandwidthPerFrame = EstimateBandwidthPerFrame(options);
        bool memoryMet = budget == 0 || estimatedMemory <= budget;
        ulong estimatedBandwidthPerSecond = EstimateBandwidthPerSecond(options);
        bool bandwidthMet = bandwidthBudget == 0 || estimatedBandwidthPerSecond <= bandwidthBudget;
        List<string> unmetBudgets = [];
        if (!memoryMet)
        {
            unmetBudgets.Add($"Estimated GPU memory {estimatedMemory:N0} bytes exceeds the {budget:N0}-byte budget.");
        }
        if (!bandwidthMet)
        {
            unmetBudgets.Add($"Estimated bandwidth {estimatedBandwidthPerSecond:N0} bytes/second exceeds the {bandwidthBudget:N0}-byte/second budget.");
        }
        if (options.UseInternalResolution && (options.QualityPreset != RendererQualityPreset.None ||
            budget > 0 || bandwidthBudget > 0))
        {
            options.QualityResolutionScaleCap = System.Math.Min(
                (float)options.RenderWidth / options.Width,
                (float)options.RenderHeight / options.Height);
        }
        else
        {
            options.QualityResolutionScaleCap = 1f;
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
        decisions.Add(new RendererFeatureSelection("Quality preset", options.QualityPreset != RendererQualityPreset.None, presetReason));

        return new RendererQualitySelection(
            options.QualityPreset, device, estimatedMemory, estimatedBandwidthPerFrame,
            budget, bandwidthBudget, memoryMet, bandwidthMet, options.QualityResolutionScaleCap,
            presetReason, Array.AsReadOnly(unmetBudgets.ToArray()), Array.AsReadOnly(decisions.ToArray()));
    }

    private static ulong EstimateBandwidthPerFrame(RendererOptions options)
    {
        ulong pixels = SaturatingMultiply(options.RenderWidth, options.RenderHeight);
        ulong bytesPerPixel = 48;
        if (options.Strategy == RenderStrategy.Deferred)
        {
            bytesPerPixel += 64;
        }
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
        ulong traffic = SaturatingMultiply(SaturatingMultiply(pixels, bytesPerPixel), System.Math.Max(1u, options.MsaaSampleCount));
        return options.EnableTaa
            ? SaturatingAdd(traffic, SaturatingMultiply((ulong)options.PostWidth * options.PostHeight, 32))
            : traffic;
    }

    private static ulong EstimateBandwidthPerSecond(RendererOptions options) =>
        SaturatingMultiply(EstimateBandwidthPerFrame(options), 60);

    internal static ulong EstimateMemory(RendererOptions options)
    {
        ulong width = options.RenderWidth;
        ulong height = options.RenderHeight;
        ulong pixels = SaturatingMultiply(width, height);
        ulong samples = System.Math.Max(1u, options.MsaaSampleCount);
        ulong bytes = SaturatingMultiply(SaturatingMultiply(pixels, 20), samples);
        if (options.Strategy == RenderStrategy.Deferred)
        {
            bytes = SaturatingAdd(bytes, SaturatingMultiply(SaturatingMultiply(pixels, 24), samples));
        }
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
            bytes = SaturatingAdd(bytes, SaturatingMultiply((ulong)options.PostWidth * options.PostHeight, 16));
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
        // Dynamic resolution requires TAA. Keep its output-sized history even when scaling down.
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

    private static bool SupportsShaderModel66(RHIDeviceCapabilities caps) =>
        caps.ShaderModelMajor > 6 || caps.ShaderModelMajor == 6 && caps.ShaderModelMinor >= 6;
}
