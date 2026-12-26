using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class RenderGraphCaptureGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void CaptureRealRendererFrame_IncludesPassTimingsResourcesAndAccessibleReport(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(backend, 320, 180, options =>
        {
            options.EnableSky = false;
            options.EnableDepthPrePass = true;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRhiDevice>();
        if (device.Capabilities.IsSoftwareAdapter)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Requires a native GPU.");
        }

        host.RunFrames(device.FrameLatency + 6);
        RenderGraphCapture capture = renderer.CaptureRenderGraph();

        Assert.Equal(backend, capture.BackendName, ignoreCase: true);
        Assert.Equal(device.CurrentFrameIndex - 1, capture.FrameIndex);
        Assert.NotEmpty(capture.Passes);
        Assert.NotEmpty(capture.Resources);
        Assert.NotEmpty(capture.Usages);
        Assert.Contains(capture.Passes, pass => pass.CpuDurationMs >= 0);
        Assert.Contains(capture.Passes, pass => pass.GpuDurationMs > 0);
        Assert.Contains(capture.Resources, resource => resource.Name == "BackBuffer");
        Assert.Contains(capture.Usages, usage => usage.PassName.Length > 0 && usage.ResourceName.Length > 0);

        string report = capture.ToHtml();
        Assert.Contains("CPU recording timeline", report);
        Assert.Contains("GPU execution timeline", report);
        Assert.Contains("Resource lifetimes", report);
        Assert.Contains("role=\"img\"", report);

        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            string reportPath = Path.Combine(
                directory,
                $"render-graph-{backend}-frame-{capture.FrameIndex:D6}-{DateTime.UtcNow:yyyyMMddTHHmmssfff}.html");
            capture.WriteHtml(reportPath);
            Assert.True(File.Exists(reportPath), $"Expected diagnostic report at {reportPath}.");
        }
    }
}
