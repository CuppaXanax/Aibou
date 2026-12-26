using System.Text.Json;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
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
        Assert.Throws<InvalidOperationException>(() => renderer.CaptureRenderGraph());
        host.RunFrames(device.FrameLatency + 6);
        RenderGraphCapture capture = renderer.CaptureRenderGraph();

        Assert.Equal(device.BackendName, capture.BackendName);
        Assert.Equal(device.CurrentFrameIndex, capture.FrameIndex);
        Assert.NotEmpty(capture.Passes);
        Assert.NotEmpty(capture.Resources);
        Assert.NotEmpty(capture.Usages);
        Assert.Contains(capture.Passes, pass => pass.CpuDurationMs > 0);
        Assert.Contains(capture.Passes, pass => pass.GpuDurationMs > 0);
        Assert.Contains(capture.Resources, resource => resource.Name == "BackBuffer");
        Assert.Contains(capture.Usages, usage => usage.PassName.Length > 0 && usage.ResourceName.Length > 0);

        string report = capture.ToHtml();
        host.RunFrames(2);
        Assert.True(renderer.CaptureRenderGraph().FrameIndex > capture.FrameIndex);
        Assert.Equal(report, capture.ToHtml());
        Assert.Contains("CPU recording timeline", report);
        Assert.Contains("GPU execution timeline", report);
        Assert.Contains("Resource lifetimes", report);
        Assert.Contains("role=\"img\"", report);

        const int window = 32;
        var profile = new GameTestRenderProfile(renderer, "graph-capture", frames: window);
        profile.RecordFrame();
        Assert.Throws<InvalidOperationException>(profile.RecordFrame);
        for (int i = 1; i < window; i++)
        {
            host.RunFrames(1);
            long start = GC.GetAllocatedBytesForCurrentThread();
            profile.RecordFrame();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.Equal(0, allocated);
        }
        Assert.Throws<InvalidOperationException>(profile.RecordFrame);
        string? output = Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES");
        string path = string.IsNullOrEmpty(output) ? Path.GetTempFileName() : Path.Combine(
            Directory.CreateDirectory(output).FullName, $"profile-{backend}.json");
        try
        {
            profile.WriteJson(path);
            using var json = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var frames = json.RootElement.GetProperty("frames");
            Assert.Equal(window, frames.GetArrayLength());
            Assert.Equal(device.CurrentFrameIndex, frames[window - 1].GetProperty("index").GetUInt64());
            Assert.Contains(frames[window - 1].EnumerateObject(), p => p.Name.StartsWith("gpu.ms/", StringComparison.Ordinal) && p.Value.GetDouble() > 0);
        }
        finally
        {
            if (string.IsNullOrEmpty(output))
            {
                File.Delete(path);
            }
        }

        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            string reportPath = Path.Combine(
                directory,
                $"render-graph-{backend}-frame-{capture.FrameIndex:D6}-{DateTime.UtcNow:yyyyMMddTHHmmssfff}.html");
            capture.WriteHtml(reportPath);
            Assert.Equal(report, File.ReadAllText(reportPath));
        }
        if (device is VulkanRhiDevice vk)
        {
            Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
        }
    }
}
