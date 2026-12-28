using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class RendererQualityProfileIntegrationTests
{
    [Fact]
    public void UnprofiledWebGpuRetainsRequestedDynamicLightingAndReportsRasterFallback()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions { Bridge = new NullWebGpuBridge() });
        var options = new RendererOptions { UseDefault3DPasses = false, EnableDynamicLighting = true };
        options.AddPathTracing();
        using var renderer = new RendererSubsystem(options, device);

        Assert.True(options.EnableDynamicLighting);
        Assert.Equal(Aibou.Rendering.Dynamic.DynamicLightingRuntimePath.RasterLightingFallback,
            renderer.GetDynamicLightingRuntimePath());
    }

    [Fact]
    public void ConstrainedWebGpuDesktopProfileUsesFallbacksAndBudgetedSettings()
    {
        using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
        {
            InitialWidth = 64,
            InitialHeight = 64,
            Bridge = new NullWebGpuBridge()
        });
        var options = new RendererOptions
        {
            Width = 64,
            Height = 64,
            UseDefault3DPasses = false,
            GpuMemoryBudgetBytes = 8UL * 1024 * 1024
        }
            .UseDesktopQuality()
            .ConstrainDeviceCapabilities(RHIDeviceCapabilityLimits.Mobile);

        using var renderer = new RendererSubsystem(options, device);

        Assert.Equal(0, renderer.EffectiveCapabilities.RayTracingTier);
        Assert.Equal(0, renderer.EffectiveCapabilities.MeshShaderTier);
        Assert.Equal(RHIShaderLanguage.Wgsl, renderer.EffectiveCapabilities.ShaderTarget.Language);
        Assert.False(renderer.Options.EnableRayTracedShadows);
        Assert.False(renderer.Options.EnableRayTracedReflections);
        Assert.False(renderer.Options.EnableDynamicLighting);
        Assert.Contains(renderer.QualitySelection.Features, static feature =>
            feature.Feature == "Ray tracing" && feature.Reason.Contains("does not expose hardware", StringComparison.Ordinal));
        Assert.Contains(renderer.QualitySelection.Features, static feature =>
            feature.Feature == "Dynamic lighting" && feature.Reason.Contains("requires a shader compiler", StringComparison.Ordinal));
        Assert.True(renderer.QualitySelection.EstimatedMemoryBytes <= renderer.QualitySelection.MemoryBudgetBytes);
        Assert.True(renderer.QualitySelection.EstimatedBandwidthBytesPerFrame > 0);
    }
}
