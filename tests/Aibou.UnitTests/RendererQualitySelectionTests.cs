using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RendererQualitySelectionTests
{
    [Fact]
    public void ForwardMasksHybridPassesForCookingAndRenderingWithoutLosingRequests()
    {
        var options = new RendererOptions
        {
            Strategy = RenderStrategy.Forward, UseDefault3DPasses = true,
            EnableRayTracedShadows = true, EnableRayTracedReflections = true,
            EnableHybridReflections = true, EnableSsr = true, EnableDynamicLighting = true
        };
        var tier = new RendererShaderTier("rt", meshShaders: false, rayTracing: true,
            shaderModel66: true, bindlessResources: true);
        RendererPassPlan Plan() => RendererPassPlan.Create(options, tier, true, RhiShaderTarget.Hlsl6_6);
        var forward = Plan();
        Assert.True(forward.Contains(RendererPassPlan.RendererPassFlags.MainGeometry));
        Assert.False(forward.Contains(RendererPassPlan.RendererPassFlags.RayTracedShadows |
            RendererPassPlan.RendererPassFlags.RayTracedReflections | RendererPassPlan.RendererPassFlags.Ssr |
            RendererPassPlan.RendererPassFlags.HybridReflections | RendererPassPlan.RendererPassFlags.DynamicLighting));
        Assert.DoesNotContain("enableDynamicLighting", RendererShaderConfiguration.GetCookRelevantOptions(options).Keys);
        options.Strategy = RenderStrategy.Hybrid;
        Assert.True(Plan().Contains(RendererPassPlan.RendererPassFlags.DynamicLighting));
        Assert.True(Plan().Contains(RendererPassPlan.RendererPassFlags.HybridReflections));
        Assert.Equal("true", RendererShaderConfiguration.GetCookRelevantOptions(options)["enableRayTracedShadows"]);
    }

    [Fact]
    public void DeferredRequiresGBufferAndScreenSpaceLighting()
    {
        var options = new RendererOptions { Strategy = RenderStrategy.Deferred, UseDefault3DPasses = true };
        var caps = default(RhiDeviceCapabilities) with { ShaderTarget = RhiShaderTarget.Hlsl6_6, MaxColorAttachments = 8 };
        var selection = RendererQualitySelector.Select(options, caps, false, true);
        Assert.Contains(selection.Features, f => f.Feature == "Deferred lighting" && f.Enabled);
        Assert.Contains(selection.Features, f => f.Feature == "Deferred lighting" &&
            f.Reason.Contains("clustered local lights", StringComparison.Ordinal));
        var plan = RendererPassPlan.Create(options, new RendererShaderTier("test", false, false, true), true, caps.ShaderTarget);
        Assert.True(plan.Contains(RendererPassPlan.RendererPassFlags.GBuffer));
        Assert.True(plan.Contains(RendererPassPlan.RendererPassFlags.DeferredLighting));
        Assert.Equal(7, PipelineVariantCache.GBufferFormats.Length);
        var forwardOptions = new RendererOptions { Strategy = RenderStrategy.Forward };
        Assert.True(RendererQualitySelector.EstimateMemory(options) >
            RendererQualitySelector.EstimateMemory(forwardOptions));
        Assert.Throws<NotSupportedException>(() => RendererQualitySelector.Select(options,
            caps with { MaxColorAttachments = 4 }, false, true));
    }

    [Theory]
    [InlineData(240u, 480u)]
    [InlineData(640u, 160u)]
    public void ImpossibleBudgetAtOneDimensionFloorPreservesValidOutput(uint width, uint height)
    {
        var options = new RendererOptions { Width = width, Height = height, GpuMemoryBudgetBytes = 1 };
        var selection = RendererQualitySelector.Select(options, default, false, false);
        Assert.False(selection.BudgetsMet);
        Assert.Equal((width, height), (options.RenderWidth, options.RenderHeight));
        options.Validate();
    }

    [Fact]
    public void CapabilityLimitsOnlyRemoveFeaturesAndReduceReportedTiers()
    {
        var hardware = new RhiDeviceCapabilities(
            "Discrete test adapter", 8UL * 1024 * 1024 * 1024, false, 6, 6, 2, 1, 1, true, true)
        {
            ShaderTarget = RhiShaderTarget.Hlsl6_6,
            MaxTextureSampleCount = 8,
            SupportsTextureCompressionBc = true,
            SupportsOutOfPassTextureClear = true
        };

        RhiDeviceCapabilities constrained = hardware.Constrain(RhiDeviceCapabilityLimits.Mobile);

        Assert.Equal(1, constrained.BindlessTier);
        Assert.Equal(0, constrained.MeshShaderTier);
        Assert.Equal(0, constrained.RayTracingTier);
        Assert.False(constrained.SupportsWaveOps);
        Assert.Equal(4u, constrained.MaxTextureSampleCount);
        Assert.Equal(2UL * 1024 * 1024 * 1024, constrained.DedicatedVideoMemoryBytes);
        Assert.Equal("6_6", constrained.ShaderTarget.Profile);

        var unsupported = hardware with { RayTracingTier = 0, MeshShaderTier = 0, SupportsWaveOps = false };
        var permissiveLimits = RhiDeviceCapabilityLimits.Mobile with
        {
            RayTracingTier = 99,
            MeshShaderTier = 99,
            SupportsWaveOps = true
        };
        RhiDeviceCapabilities stillUnsupported = unsupported.Constrain(permissiveLimits);
        Assert.Equal(0, stillUnsupported.RayTracingTier);
        Assert.Equal(0, stillUnsupported.MeshShaderTier);
        Assert.False(stillUnsupported.SupportsWaveOps);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            hardware.Constrain(RhiDeviceCapabilityLimits.Mobile with { BindlessTier = -1 }));
    }

    [Fact]
    public void MobileAndDesktopProfilesAreOptInAndProvideDifferentStartingSettings()
    {
        var defaults = new RendererOptions();
        Assert.Equal(RendererQualityPreset.None, defaults.QualityPreset);
        Assert.True(defaults.EnableProbeGi);

        var mobile = new RendererOptions { Width = 800, Height = 600 }.UseMobileQuality();
        Assert.Equal(RendererQualityPreset.Mobile, mobile.QualityPreset);
        Assert.Equal((640u, 480u), (mobile.InternalWidth, mobile.InternalHeight));
        Assert.False(mobile.EnableProbeGi);
        Assert.Equal(512u, mobile.ShadowMapSize);

        var desktop = new RendererOptions().UseDesktopQuality();
        Assert.Equal(RendererQualityPreset.Desktop, desktop.QualityPreset);
        Assert.True(desktop.EnableProbeGi);
        Assert.True(desktop.EnableRayTracedReflections);
        Assert.Equal(2048u, desktop.ShadowMapSize);
    }

    [Theory]
    [InlineData(RhiDeviceClass.Unknown, RendererQualityPreset.Mobile)]
    [InlineData(RhiDeviceClass.Software, RendererQualityPreset.Mobile)]
    [InlineData(RhiDeviceClass.Mobile, RendererQualityPreset.Mobile)]
    [InlineData(RhiDeviceClass.Integrated, RendererQualityPreset.Mobile)]
    [InlineData(RhiDeviceClass.Discrete, RendererQualityPreset.Desktop)]
    [InlineData(RhiDeviceClass.HighPerformance, RendererQualityPreset.Desktop)]
    public void AutomaticProfileUsesConservativeClassificationFallback(
        RhiDeviceClass deviceClass,
        RendererQualityPreset expectedPreset)
    {
        var capabilities = deviceClass switch
        {
            RhiDeviceClass.Unknown => new RhiDeviceCapabilities("Unknown", 0, false, 0, 0, 0, 0, 0, false, false),
            RhiDeviceClass.Software => new RhiDeviceCapabilities("Software", 0, true, 6, 6, 0, 0, 0, true, false),
            RhiDeviceClass.Mobile => new RhiDeviceCapabilities("Mobile", 2UL * 1024 * 1024 * 1024, false, 6, 6, 0, 0, 0, true, false)
            {
                MemoryTopology = RhiMemoryTopology.Unified
            },
            RhiDeviceClass.Integrated => new RhiDeviceCapabilities("Integrated", 8UL * 1024 * 1024 * 1024, false, 6, 6, 0, 0, 0, true, false)
            {
                MemoryTopology = RhiMemoryTopology.Unified
            },
            RhiDeviceClass.Discrete => new RhiDeviceCapabilities("Discrete", 4UL * 1024 * 1024 * 1024, false, 6, 6, 0, 0, 0, true, false)
            {
                MemoryTopology = RhiMemoryTopology.Discrete
            },
            _ => new RhiDeviceCapabilities("High performance", 8UL * 1024 * 1024 * 1024, false, 6, 6, 0, 0, 0, true, false)
            {
                MemoryTopology = RhiMemoryTopology.Discrete
            }
        };
        var options = new RendererOptions { Width = 640, Height = 360 }.UseAutomaticQuality();

        RendererQualitySelection selection = RendererQualitySelector.Select(
            options, capabilities, hasRayTracingInterface: false, hasShaderCompiler: false);

        Assert.Equal(expectedPreset, selection.Preset);
        Assert.Contains(deviceClass.ToString(), selection.PresetSelectionReason, StringComparison.Ordinal);
    }

    [Fact]
    public void MobileClassificationCeilingDrivesAutomaticPresetWithoutChangingHardwareFacts()
    {
        var hardware = new RhiDeviceCapabilities(
            "Discrete", 8UL * 1024 * 1024 * 1024, false, 6, 6, 2, 1, 1, true, true)
        {
            MemoryTopology = RhiMemoryTopology.Discrete
        };
        RhiDeviceCapabilities constrained = hardware.Constrain(RhiDeviceCapabilityLimits.Mobile);
        var options = new RendererOptions().UseAutomaticQuality();

        RendererQualitySelection selection = RendererQualitySelector.Select(
            options, constrained, hasRayTracingInterface: true, hasShaderCompiler: true);

        Assert.Equal(RhiDeviceClass.Mobile, selection.Device.DeviceClass);
        Assert.True(selection.Device.RecommendedGpuMemoryBudgetBytes <= 512UL * 1024 * 1024);
        Assert.Equal(RendererQualityPreset.Mobile, selection.Preset);
        Assert.Equal(RhiMemoryTopology.Discrete, constrained.MemoryTopology);
        Assert.False(constrained.SupportsRayTracing);
    }

    [Fact]
    public void BandwidthBudgetScalesFromFullOutputAndReportsUnmetFloor()
    {
        static RendererOptions MinimalOptions(ulong budget) => new()
        {
            Width = 640,
            Height = 360,
            EnableSky = false,
            EnableSsao = false,
            EnableProbeGi = false,
            EnableSsr = false,
            EnableHybridReflections = false,
            EnableTaa = false,
            EnableBloom = false,
            EnableAtmosphere = false,
            EnableRayTracedShadows = false,
            EnableRayTracedReflections = false,
            EnableClusteredLighting = false,
            EnableDynamicLighting = false,
            GpuBandwidthBudgetBytesPerSecond = budget
        };
        var capabilities = new RhiDeviceCapabilities("Budget test", 0, false, 6, 6, 0, 0, 0, true, false);

        var feasibleOptions = MinimalOptions(250_000_000);
        RendererQualitySelection feasible = RendererQualitySelector.Select(
            feasibleOptions, capabilities, hasRayTracingInterface: false, hasShaderCompiler: false);
        Assert.True(feasibleOptions.UseInternalResolution);
        Assert.True(feasible.BandwidthBudgetMet);
        Assert.True(feasible.MaximumRenderScale < 1f);
        Assert.Equal(640u, feasibleOptions.Width);

        var impossibleOptions = MinimalOptions(1_000_000);
        RendererQualitySelection impossible = RendererQualitySelector.Select(
            impossibleOptions, capabilities, hasRayTracingInterface: false, hasShaderCompiler: false);
        Assert.False(impossible.BandwidthBudgetMet);
        Assert.False(impossible.BudgetsMet);
        Assert.NotEmpty(impossible.UnmetBudgetReasons);
        Assert.True(impossibleOptions.UseInternalResolution);
    }

    [Fact]
    public void DesktopProfileFallsBackAndDowngradesAgainstAnExplicitMemoryBudget()
    {
        var capabilities = new RhiDeviceCapabilities(
            "Integrated test adapter", 4UL * 1024 * 1024 * 1024, false, 6, 6, 1, 0, 0, true, false)
        {
            ShaderTarget = RhiShaderTarget.Hlsl6_6,
            MemoryTopology = RhiMemoryTopology.Unified,
            MaxTextureSampleCount = 1
        };
        var options = new RendererOptions
        {
            Width = 640,
            Height = 360,
            GpuMemoryBudgetBytes = 16UL * 1024 * 1024
        }.UseDesktopQuality();

        RendererQualitySelection selection = RendererQualitySelector.Select(
            options, capabilities, hasRayTracingInterface: false, hasShaderCompiler: true);

        Assert.False(options.EnableRayTracedShadows);
        Assert.False(options.EnableRayTracedReflections);
        Assert.Contains(selection.Features, static f => f.Feature == "Ray tracing" && !f.Enabled &&
            f.Reason.Contains("does not expose hardware ray tracing", StringComparison.Ordinal));
        Assert.False(options.EnableProbeGi);
        Assert.Equal(256u, options.ShadowMapSize);
        Assert.True(selection.EstimatedMemoryBytes <= selection.MemoryBudgetBytes);
        Assert.True(selection.EstimatedBandwidthBytesPerFrame > 0);
        Assert.True(selection.EstimatedBandwidthBytesPerSecond >= selection.EstimatedBandwidthBytesPerFrame);
    }

    [Fact]
    public void DeviceClassificationUsesMemoryTopologyAndConservativeBudgets()
    {
        var integrated = new RhiDeviceCapabilities(
            "Integrated", 8UL * 1024 * 1024 * 1024, false, 6, 6, 1, 0, 0, true, false)
        {
            MemoryTopology = RhiMemoryTopology.Unified
        };
        var discrete = integrated with { MemoryTopology = RhiMemoryTopology.Discrete };

        Assert.Equal(RhiDeviceClass.Integrated, integrated.Classification.DeviceClass);
        Assert.Equal(RhiDeviceClass.HighPerformance, discrete.Classification.DeviceClass);
        Assert.True(integrated.Classification.RecommendedGpuMemoryBudgetBytes <
            integrated.DedicatedVideoMemoryBytes);
        Assert.True(discrete.Classification.EstimatedMemoryBandwidthBytesPerSecond >
            integrated.Classification.EstimatedMemoryBandwidthBytesPerSecond);
        Assert.True(discrete.Classification.MemoryEstimateIsHeuristic);
    }

    [Fact]
    public void UnsupportedRequestsFallBackAndExposeReasons()
    {
        var capabilities = new RhiDeviceCapabilities(
            "Web shader device", 0, false, 1, 0, 0, 0, 0, true, false)
        {
            ShaderTarget = RhiShaderTarget.Wgsl,
            MaxTextureSampleCount = 1
        };
        var options = new RendererOptions
        {
            EnableRayTracedShadows = true,
            EnableRayTracedReflections = true,
            EnableDynamicLighting = true,
            EnableHybridReflections = true,
            EnableAtmosphere = true
        };

        RendererQualitySelection selection = RendererQualitySelector.Select(
            options, capabilities, hasRayTracingInterface: false, hasShaderCompiler: false);

        Assert.False(options.EnableRayTracedShadows);
        Assert.False(options.EnableRayTracedReflections);
        Assert.False(options.EnableDynamicLighting);
        Assert.False(options.EnableHybridReflections);
        Assert.True(options.EnableSsr);
        Assert.False(options.EnableAtmosphere);
        Assert.Contains(selection.Features, static f => f.Feature == "Hybrid reflections" &&
            f.Reason.Contains("Fell back to screen-space reflections", StringComparison.Ordinal));
        Assert.Contains(selection.Features, static f => f.Feature == "Dynamic lighting" && !f.Enabled &&
            f.Reason.Contains("requires a shader compiler", StringComparison.Ordinal));
    }
}
