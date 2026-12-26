using System.Diagnostics;
using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class CreativePostVisualAcceptanceTests(ITestOutputHelper output)
{
    private const uint Width = 160;
    private const uint Height = 120;
    private const int WarmupFrames = 8;
    private const int MeasuredFrames = 30;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void NativeCinematicSmaaMsaaVisualsAndBudgets(string backend)
    {
        string captureDirectory = Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES")
            ?? throw new InvalidOperationException("Set AIBOU_CREATIVE_CAPTURES to a writable directory before running this native acceptance test.");
        Directory.CreateDirectory(captureDirectory);

        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        ScenarioCapture neutral = CaptureScenario(backend, Scenario.Neutral);
        if (neutral.MaxSampleCount < 4)
        {
            throw Xunit.Sdk.SkipException.ForSkip(
                $"{backend} reports a maximum scene attachment sample count of {neutral.MaxSampleCount}; MSAA=4 is required.");
        }

        ScenarioCapture cinematic = CaptureScenario(backend, Scenario.Cinematic);
        ScenarioCapture smaa = CaptureScenario(backend, Scenario.Smaa);
        ScenarioCapture msaa = CaptureScenario(backend, Scenario.Msaa);

        SaveCapture(captureDirectory, backend, "neutral", neutral.Display);
        SaveCapture(captureDirectory, backend, "combined-cinematic", cinematic.Display);
        SaveCapture(captureDirectory, backend, "smaa", smaa.Display);
        SaveCapture(captureDirectory, backend, "msaa4", msaa.Display);

        Assert.Contains("SsrPass", cinematic.PassNames);
        Assert.Contains("TaaPass", cinematic.PassNames);
        Assert.Contains("DepthOfFieldPass", cinematic.PassNames);
        Assert.Contains("MotionBlurPass", cinematic.PassNames);
        Assert.Contains("BloomPass", cinematic.PassNames);
        Assert.Contains("SmaaEdgePass", smaa.PassNames);
        Assert.Contains("SmaaBlendWeightsPass", smaa.PassNames);
        Assert.Contains("SmaaPass", smaa.PassNames);
        Assert.Contains("MsaaResolvePass", msaa.PassNames);

        AssertRgbDelta(neutral.Display, cinematic.Display, backend, "combined cinematic", 0.15f, 32);
        AssertRgbDelta(neutral.Display, smaa.Display, backend, "SMAA", 0.01f, 8);
        AssertRgbDelta(neutral.Display, msaa.Display, backend, "4x MSAA", 0.01f, 8);

        ReportMetrics(backend, "neutral", neutral.Metrics);
        ReportMetrics(backend, "combined-cinematic", cinematic.Metrics);
        ReportMetrics(backend, "smaa", smaa.Metrics);
        ReportMetrics(backend, "msaa4", msaa.Metrics);
    }

    private static ScenarioCapture CaptureScenario(string backend, Scenario scenario)
    {
        using IAibouHost host = PrismGpuFixture.CreateHost(backend, Width, Height, options =>
        {
            options.EnableSky = false;
            options.EnableSsao = false;
            options.EnableProbeGi = false;
            options.EnableFxaa = false;
            options.EnableSmaa = false;
            options.EnableTaa = false;
            options.EnableSsr = false;
            options.EnableDepthOfField = false;
            options.EnableMotionBlur = false;
            options.EnableBloom = false;
            options.MsaaSampleCount = 1;

            switch (scenario)
            {
                case Scenario.Cinematic:
                    options.UseCinematicPostPreset();
                    options.DofFocusDistance = 3.5f;
                    options.DofFocalRange = 0.4f;
                    options.DofMaxBlurRadius = 10f;
                    options.MotionBlurIntensity = 0.8f;
                    break;
                case Scenario.Smaa:
                    options.EnableSmaa = true;
                    break;
                case Scenario.Msaa:
                    options.MsaaSampleCount = 4;
                    break;
            }
        });
        host.Start();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        renderer.Scene.Camera = PrismGpuFixture.CreateCamera(Width, Height, Vector3.Zero, distance: 5f);
        renderer.Scene.Exposure = 1f;
        renderer.Scene.Tonemap = TonemapMode.None;
        renderer.Scene.BloomIntensity = 0f;
        renderer.Scene.VignetteStrength = 0f;
        renderer.Scene.FilmGrainIntensity = 0f;
        renderer.Scene.ChromaticAberration = 0f;
        renderer.Scene.LensDistortion = 0f;
        renderer.Scene.LensFlareIntensity = 0f;
        renderer.Scene.LensDirtIntensity = 0f;

        if (scenario == Scenario.Cinematic)
        {
            new PostProcessProfile("Creative post cinematic")
            {
                Exposure = 1f,
                Tonemap = TonemapMode.Aces,
                BloomIntensity = 0.7f,
                BloomThreshold = 0.55f,
                VignetteIntensity = 0.6f,
                FilmGrainIntensity = 0.45f,
                ChromaticAberration = 5f,
                LensDistortion = 0.16f,
                LensFlareIntensity = 1.25f,
                LensDirtIntensity = 0.65f
            }.ApplyTo(renderer.Scene);
        }

        AssetHandle<AibouMesh> mesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(0.62f, 0.58f));
        AssetHandle<AibouMaterial> edgeMaterial = RegisterUnlit(content, "CreativePostEdge",
            new Vector4(0.9f, 0.92f, 1f, 1f), Vector4.Zero);
        AssetHandle<AibouMaterial> highlightMaterial = RegisterUnlit(content, "CreativePostHighlight",
            new Vector4(1f, 0.55f, 0.15f, 1f), new Vector4(8f, 3.5f, 0.8f, 0f));

        renderer.Scene.AddInstance(mesh, edgeMaterial,
            Matrix4x4.CreateRotationZ(0.43f) * Matrix4x4.CreateTranslation(0.38f, 0.05f, 0f));
        renderer.Scene.AddInstance(mesh, highlightMaterial,
            Matrix4x4.CreateScale(0.55f) * Matrix4x4.CreateTranslation(-0.78f, 0.46f, -0.7f));
        renderer.Scene.AddInstance(mesh, edgeMaterial,
            Matrix4x4.CreateScale(0.72f) * Matrix4x4.CreateRotationZ(-0.29f) *
            Matrix4x4.CreateTranslation(-0.35f, -0.55f, 0.85f));
        uint movingHighlight = renderer.Scene.AddInstance(mesh, highlightMaterial,
            Matrix4x4.CreateScale(0.38f) * Matrix4x4.CreateTranslation(-0.55f, -0.12f, 0.35f));

        for (int frame = 0; frame < 10; frame++)
        {
            float x = -0.55f + frame * 0.12f;
            renderer.Scene.UpdateTransform(movingHighlight,
                Matrix4x4.CreateScale(0.38f) * Matrix4x4.CreateTranslation(x, -0.12f, 0.35f));
            host.RunFrames(1);
        }

        if (scenario == Scenario.Cinematic)
        {
            string[] passes = renderer.RenderGraphPasses.Select(static pass => pass.Name).ToArray();
            Assert.Contains("SsrPass", passes);
            Assert.Contains("TaaPass", passes);
            Assert.Contains("DepthOfFieldPass", passes);
            Assert.Contains("MotionBlurPass", passes);
            Assert.Contains("BloomPass", passes);
        }

        _ = PrismGpuFixture.Capture(renderer, host);
        byte[] rgba = MaterialShaderE2ETests.ReadBackbuffer(host, out uint width, out uint height);
        GameTestFrameCapture display = new(width, height, rgba);
        FrameMetrics metrics = MeasureFrames(host, host.Services.GetRequiredService<IRhiDevice>());
        return new ScenarioCapture(
            display,
            renderer.RenderGraphPasses.Select(static pass => pass.Name).ToArray(),
            renderer.RhiDevice.Capabilities.MaxTextureSampleCount,
            metrics);
    }

    private static AssetHandle<AibouMaterial> RegisterUnlit(
        ContentManager content,
        string name,
        Vector4 color,
        Vector4 emissive) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = name,
            ShaderTemplate = ShaderLibrary.UnlitTemplateName,
            Vectors = new(StringComparer.OrdinalIgnoreCase)
            {
                [MaterialParameterNames.BaseColor] = color,
                [MaterialParameterNames.Emissive] = emissive
            }
        });

    private static FrameMetrics MeasureFrames(IAibouHost host, IRhiDevice device)
    {
        for (int i = 0; i < WarmupFrames; i++)
        {
            host.RunFrames(1);
        }

        device.WaitIdle();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        double[] cpuMilliseconds = new double[MeasuredFrames];
        double[] gpuMilliseconds = new double[MeasuredFrames];
        long[] allocatedBytes = new long[MeasuredFrames];
        int gpuSamples = 0;
        for (int frame = 0; frame < MeasuredFrames; frame++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            host.RunFrames(1);
            cpuMilliseconds[frame] =
                (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            allocatedBytes[frame] = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            double gpuFrameMilliseconds = device.LastGpuFrameTimeMs;
            if (gpuFrameMilliseconds > 0d && double.IsFinite(gpuFrameMilliseconds))
            {
                gpuMilliseconds[gpuSamples++] = gpuFrameMilliseconds;
            }
        }
        device.WaitIdle();

        double cpuP95 = Percentile(cpuMilliseconds, 0.95d);
        double allocationP95 = Percentile(allocatedBytes, 0.95d);
        double gpuP95 = gpuSamples == 0 ? double.NaN : Percentile(gpuMilliseconds.AsSpan(0, gpuSamples), 0.95d);
        Assert.True(cpuP95 < 100d, $"CPU frame p95 {cpuP95:F2} ms exceeded the 100 ms smoke budget.");
        Assert.True(allocationP95 <= 4096d,
            $"Managed allocation p95 {allocationP95:F0} bytes/frame exceeded the 4096-byte steady-state budget.");
        if (gpuSamples >= MeasuredFrames / 2)
        {
            Assert.True(gpuP95 < 100d, $"GPU frame p95 {gpuP95:F2} ms exceeded the 100 ms smoke budget.");
        }

        return new FrameMetrics(
            Percentile(cpuMilliseconds, 0.50d),
            cpuP95,
            Percentile(cpuMilliseconds, 0.99d),
            Percentile(allocatedBytes, 0.50d),
            allocationP95,
            Percentile(allocatedBytes, 0.99d),
            gpuSamples,
            gpuP95);
    }

    private static double Percentile(ReadOnlySpan<double> samples, double percentile)
    {
        double[] sorted = samples.ToArray();
        Array.Sort(sorted);
        int index = Math.Clamp((int)Math.Ceiling(percentile * sorted.Length) - 1, 0, sorted.Length - 1);
        return sorted[index];
    }

    private static double Percentile(ReadOnlySpan<long> samples, double percentile)
    {
        long[] sorted = samples.ToArray();
        Array.Sort(sorted);
        int index = Math.Clamp((int)Math.Ceiling(percentile * sorted.Length) - 1, 0, sorted.Length - 1);
        return sorted[index];
    }

    private void ReportMetrics(string backend, string label, FrameMetrics metrics)
    {
        output.WriteLine(
            $"{backend}/{label}: CPU frame ms p50/p95/p99={metrics.CpuP50:F2}/{metrics.CpuP95:F2}/{metrics.CpuP99:F2}; " +
            $"managed bytes/frame p50/p95/p99={metrics.AllocP50:F0}/{metrics.AllocP95:F0}/{metrics.AllocP99:F0}; " +
            (metrics.GpuSamples > 0
                ? $"GPU frame p95={metrics.GpuP95:F2} ms ({metrics.GpuSamples} samples)."
                : "GPU frame timing unavailable."));
    }

    private static void SaveCapture(string directory, string backend, string label, GameTestFrameCapture capture) =>
        capture.SavePng(Path.Combine(directory, $"creative-post-{backend}-{label}.png"));

    private void AssertRgbDelta(
        GameTestFrameCapture control,
        GameTestFrameCapture effect,
        string backend,
        string label,
        float minimumMeanDifference,
        int minimumChangedPixels)
    {
        Assert.Equal(control.Width, effect.Width);
        Assert.Equal(control.Height, effect.Height);
        (float meanDifference, int changedPixels) = CompareRgb(control, effect, channelThreshold: 4);
        output.WriteLine(
            $"{backend}/{label}: RGB mean absolute delta={meanDifference:F4}/255; changed RGB pixels={changedPixels}.");
        Assert.True(meanDifference >= minimumMeanDifference && changedPixels >= minimumChangedPixels,
            $"{backend}/{label} did not produce a measurable RGB effect (mean delta {meanDifference:F4}, changed pixels {changedPixels}).");
    }

    private static (float MeanDifference, int ChangedPixels) CompareRgb(
        GameTestFrameCapture left,
        GameTestFrameCapture right,
        byte channelThreshold)
    {
        ReadOnlySpan<byte> a = left.RgbaPixels;
        ReadOnlySpan<byte> b = right.RgbaPixels;
        long totalDifference = 0;
        int changedPixels = 0;
        int pixelCount = checked((int)(left.Width * left.Height));
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            int offset = pixel * 4;
            int red = Math.Abs(a[offset] - b[offset]);
            int green = Math.Abs(a[offset + 1] - b[offset + 1]);
            int blue = Math.Abs(a[offset + 2] - b[offset + 2]);
            totalDifference += red + green + blue;
            if (Math.Max(red, Math.Max(green, blue)) >= channelThreshold)
            {
                changedPixels++;
            }
        }

        return ((float)totalDifference / (pixelCount * 3f), changedPixels);
    }

    private enum Scenario
    {
        Neutral,
        Cinematic,
        Smaa,
        Msaa
    }

    private sealed record ScenarioCapture(
        GameTestFrameCapture Display,
        string[] PassNames,
        uint MaxSampleCount,
        FrameMetrics Metrics);

    private readonly record struct FrameMetrics(
        double CpuP50,
        double CpuP95,
        double CpuP99,
        double AllocP50,
        double AllocP95,
        double AllocP99,
        int GpuSamples,
        double GpuP95);
}
