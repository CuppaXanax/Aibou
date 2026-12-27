using System.Text.Json;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class RenderGraphCaptureGpuTests
{
    private sealed class InspectionTargetPass : IRenderPass
    {
        private RenderGraphResourceId _target;

        public string Name => "InspectionTargetPass";
        public RenderPassStage Stage => RenderPassStage.Overlay;
        public int Order => int.MaxValue;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture("InspectionTarget", new RHITextureDesc(
                13, 7, RHIFormat.R8G8B8A8_UNorm,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource));
            builder.UseTexture(_target, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            var target = context.GetTexture(_target);
            context.CommandList.SetRenderTargets([target]);
            context.CommandList.ClearRenderTarget(target, new Color4(1f, 0.25f, 0f, 1f));
        }
    }

    private sealed class InspectionHdrTargetPass : IRenderPass
    {
        private RenderGraphResourceId _target;

        public string Name => "InspectionHdrTargetPass";
        public RenderPassStage Stage => RenderPassStage.Overlay;
        public int Order => int.MaxValue;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture("InspectionHdrTarget", new RHITextureDesc(
                13, 7, RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource));
            builder.UseTexture(_target, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            context.CommandList.SetRenderTargets([context.GetTexture(_target)]);
            context.CommandList.ClearRenderTarget(
                context.GetTexture(_target),
                new Color4(1.5f, -0.5f, 2f, 0.25f));
        }
    }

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
        var device = host.Services.GetRequiredService<IRHIDevice>();
        Assert.Throws<InvalidOperationException>(() => renderer.CaptureRenderGraph());
        host.RunFrames(device.FrameLatency + 6);
        RenderGraphCapture capture = renderer.CaptureRenderGraph();

        Assert.Equal(device.BackendName, capture.BackendName);
        Assert.Equal(device.CurrentFrameIndex, capture.FrameIndex);
        Assert.NotEmpty(capture.Passes);
        Assert.NotEmpty(capture.Resources);
        Assert.NotEmpty(capture.Usages);
        Assert.Contains(capture.Passes, pass => pass.CpuDurationMs > 0);
        Assert.Contains(capture.Passes, pass => pass.HasGpuTiming && pass.GpuDurationMs >= 0);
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
            Assert.Contains(frames[window - 1].EnumerateObject(), p => p.Name.StartsWith("gpu.ms/", StringComparison.Ordinal) &&
                p.Value.ValueKind == JsonValueKind.Number && p.Value.GetDouble() > 0);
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
        if (device is VulkanRHIDevice vk)
        {
            Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void ParallelGraphicsAndAsyncCompute_ReportRealPerQueueGpuTimings(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(
            backend,
            160,
            90,
            options =>
            {
                options.EnableSky = false;
                options.EnableClusteredLighting = true;
            },
            configureBuilder: builder => builder
                .AddSingleton<IRenderPass>(new ParallelClearGpuTimingPass("ParallelTimingA", order: 100))
                .AddSingleton<IRenderPass>(new ParallelClearGpuTimingPass("ParallelTimingB", order: 101)));
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var device = host.Services.GetRequiredService<IRHIDevice>();

        host.RunFrames(device.FrameLatency + 6);
        RenderGraphCapture capture = renderer.CaptureRenderGraph();

        Assert.True(renderer.ParallelPassesLastFrame >= 2);
        RenderGraphPassCapture parallelA = Assert.Single(capture.Passes, p => p.Name == "ParallelTimingA");
        RenderGraphPassCapture parallelB = Assert.Single(capture.Passes, p => p.Name == "ParallelTimingB");

        Assert.Equal(RHIQueueType.Graphics, parallelA.Queue);
        Assert.Equal(RHIQueueType.Graphics, parallelB.Queue);
        if (device.SupportsTimestamps(RHIQueueType.Graphics))
        {
            Assert.True(parallelA.HasGpuTiming);
            Assert.True(parallelB.HasGpuTiming);
            Assert.True(double.IsFinite(parallelA.GpuStartMs) && parallelA.GpuStartMs >= 0);
            Assert.True(double.IsFinite(parallelA.GpuDurationMs) && parallelA.GpuDurationMs >= 0);
            Assert.True(double.IsFinite(parallelB.GpuStartMs) && parallelB.GpuStartMs >= 0);
            Assert.True(double.IsFinite(parallelB.GpuDurationMs) && parallelB.GpuDurationMs >= 0);
        }
        else
        {
            Assert.False(parallelA.HasGpuTiming);
            Assert.Equal(0, parallelA.GpuDurationMs);
            Assert.False(parallelB.HasGpuTiming);
            Assert.Equal(0, parallelB.GpuDurationMs);
        }

        RenderGraphPassCapture clusterPass = Assert.Single(capture.Passes, p => p.Name == "ClusterLightCullPass");
        RHIQueueType expectedQueue = device.SupportsAsyncCompute ? RHIQueueType.Compute : RHIQueueType.Graphics;
        Assert.Equal(expectedQueue, clusterPass.Queue);
        if (device.SupportsTimestamps(expectedQueue))
        {
            Assert.True(clusterPass.HasGpuTiming);
            Assert.True(double.IsFinite(clusterPass.GpuStartMs) && clusterPass.GpuStartMs >= 0);
            Assert.True(double.IsFinite(clusterPass.GpuDurationMs) && clusterPass.GpuDurationMs >= 0);
        }
        else
        {
            Assert.False(clusterPass.HasGpuTiming);
            Assert.Equal(0, clusterPass.GpuDurationMs);
        }

        if (device is VulkanRHIDevice vk)
        {
            Assert.True(vk.ValidationErrorCount == 0, string.Join(Environment.NewLine, vk.ValidationMessages));
        }
    }

    private sealed class ParallelClearGpuTimingPass(string name, int order) : IRenderPass
    {
        private RenderGraphResourceId _target;
        public string Name => name;
        public RenderPassStage Stage => RenderPassStage.PostProcess;
        public int Order => order;
        public bool CanRecordConcurrently => true;

        public void Setup(RenderGraphBuilder builder)
        {
            _target = builder.DeclareTransientTexture(name + "_Target", new RHITextureDesc(
                32u + (uint)(order % 2), 32, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource));
            builder.UseTexture(_target, RHIResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            var target = context.GetTexture(_target);
            context.CommandList.SetRenderTargets([target]);
            context.CommandList.ClearRenderTarget(target, new Color4(0.1f, 0.2f, 0.3f, 1f));
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void InspectionRequest_ReadsSelectedTransientTexturePixels(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(
            backend,
            320,
            180,
            options =>
            {
                options.EnableSky = false;
                options.EnableDepthPrePass = false;
            },
            builder => builder.AddRenderPass(_ => new InspectionTargetPass()));
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.RequestRenderGraphResourceInspection("InspectionTarget");
        host.RunFrames(1);

        RenderGraphResourceInspection inspection = Assert.IsType<RenderGraphResourceInspection>(
            renderer.CaptureRenderGraphResourceInspection());
        Assert.True(inspection.Succeeded, inspection.Detail);
        Assert.Equal((uint)13, inspection.Width);
        Assert.Equal((uint)7, inspection.Height);
        Assert.Equal(13 * 7 * 4, inspection.Data.Length);
        Assert.Equal(new RenderGraphRgba8Pixel(255, 64, 0, 255), inspection.GetTexturePixel(4, 3));
        string report = inspection.ToHtml();
        Assert.Contains("Click a pixel", report);
        Assert.Contains("putImageData", report);
        SaveInspection(inspection, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void InspectionRequest_ReadsExactRgba16FloatIntermediatePixels(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(
            backend,
            320,
            180,
            options =>
            {
                options.EnableSky = false;
                options.EnableDepthPrePass = false;
            },
            builder => builder.AddRenderPass(_ => new InspectionHdrTargetPass()));
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        renderer.RequestRenderGraphResourceInspection("InspectionHdrTarget", maxBytes: 13 * 7 * 8);
        host.RunFrames(1);

        RenderGraphResourceInspection inspection = Assert.IsType<RenderGraphResourceInspection>(
            renderer.CaptureRenderGraphResourceInspection());
        Assert.True(inspection.Succeeded, inspection.Detail);
        Assert.Equal(RHIFormat.R16G16B16A16_Float, inspection.Format);
        Assert.True(inspection.Data.IsEmpty);
        Assert.Equal(13 * 7 * 4, inspection.HalfData.Length);
        RenderGraphRgba16FloatPixel pixel = inspection.GetTexturePixelRgba16Float(4, 3);
        Assert.Equal((Half)1.5f, pixel.R);
        Assert.Equal((Half)(-0.5f), pixel.G);
        Assert.Equal((Half)2f, pixel.B);
        Assert.Equal((Half)0.25f, pixel.A);
        string report = inspection.ToHtml();
        Assert.Contains("Preview uses Reinhard tone mapping", report);
        Assert.Contains("RGBA16F", report);
        SaveInspection(inspection, backend);
    }

    private static void SaveInspection(RenderGraphResourceInspection inspection, string backend)
    {
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            inspection.WriteHtml(Path.Combine(directory, $"{inspection.ResourceName}-{backend}.html"));
        }
    }
}
