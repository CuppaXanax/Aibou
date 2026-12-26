using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class PhysicalColorGpuAcceptanceTests
{
    private const int Width = 96;
    private const int Height = 54;

    private const string ChannelCycleSrgbCube = """
        TITLE "physical color channel cycle"
        LUT_3D_SIZE 2
        DOMAIN_MIN 0 0 0
        DOMAIN_MAX 1 1 1
        0 0 0
        0 1 0
        0 0 1
        0 1 1
        1 0 0
        1 1 0
        1 0 1
        1 1 1
        """;

    private readonly ITestOutputHelper _output;

    public PhysicalColorGpuAcceptanceTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void WindowsDisplayTransitionsRebuildOutputAndReturnToSdr(string backend)
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("AIBOU_WINDOWED_ACCEPTANCE") != "1")
        {
            throw Xunit.Sdk.SkipException.ForSkip("Set AIBOU_WINDOWED_ACCEPTANCE=1 on an interactive Windows desktop.");
        }
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }
        using IAibouHost host = PrismGpuFixture.CreateHost(backend, 320, 180,
            configureBuilder: builder => builder.UseWindowsPlatform(window =>
            {
                window.Width = 320;
                window.Height = 180;
                window.Title = "Aibou display acceptance";
                window.Resizable = false;
            }));
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        IRhiDevice device = renderer.RhiDevice;
        Assert.True(device.HasSwapChain);
        foreach (PhysicalDisplayOutputMode request in new[]
            { PhysicalDisplayOutputMode.Hdr10Pq, PhysicalDisplayOutputMode.ScRgb, PhysicalDisplayOutputMode.SdrSrgb })
        {
            renderer.Scene.Imaging = new PhysicalImagingSettings
            {
                ExposureSource = PhysicalExposureSource.Manual,
                OutputMode = request
            };
            host.RunFrames(4);
            device.WaitIdle();
            RhiDisplayOutputCapabilities caps = device.DisplayOutputCapabilities;
            var selected = PhysicalDisplayOutput.SelectMode(request,
                new PhysicalDisplayCapabilities(caps.SupportsSdrSrgb, caps.SupportsHdr10Pq, caps.SupportsScRgb, 600f));
            _output.WriteLine($"{backend}: requested {request}, actual {device.ActualDisplayOutputMode}, format {device.BackBufferFormat}");
            Assert.Equal((RhiDisplayOutputMode)selected, device.ActualDisplayOutputMode);
            if (selected == PhysicalDisplayOutputMode.Hdr10Pq)
            {
                Assert.Equal(RhiFormat.R10G10B10A2_UNorm, device.BackBufferFormat);
            }
            else if (selected == PhysicalDisplayOutputMode.ScRgb)
            {
                Assert.Equal(RhiFormat.R16G16B16A16_Float, device.BackBufferFormat);
            }
        }
        Assert.Equal(RhiDisplayOutputMode.SdrSrgb, device.ActualDisplayOutputMode);
        if (device is Aibou.Rhi.Vulkan.VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void HeadlessHdrRequestUsesActualSdrAndDisplayLutMatchesCpuWithPngCapture(string backend)
    {
        string? captureRoot = Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES");

        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        _output.WriteLine($"Backend {backend}: {(available ? "available" : "unavailable")} — {detail}");
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(backend, Width, Height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = renderer.RhiDevice;

        var imaging = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Manual,
            FNumber = 1d,
            ExposureTimeSeconds = 1d,
            Iso = 100d,
            DisplayTransform = PhysicalDisplayTransform.Aces,
            OutputMode = PhysicalDisplayOutputMode.Hdr10Pq
        };
        imaging.SetDisplayViewLutCube(ChannelCycleSrgbCube);
        imaging.ColorGrade.Gain = new Vector3(0.72f, 0.8f, 0.9f);
        renderer.Scene.Imaging = imaging;
        renderer.Scene.VignetteStrength = 0f;
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, distance: 5f);

        RhiDisplayOutputCapabilities rhiCapabilities = device.DisplayOutputCapabilities;
        var physicalCapabilities = new PhysicalDisplayCapabilities(
            rhiCapabilities.SupportsSdrSrgb,
            rhiCapabilities.SupportsHdr10Pq,
            rhiCapabilities.SupportsScRgb,
            maximumLuminanceNits: 100f);
        Assert.False(device.HasSwapChain, "The acceptance fixture is required to remain headless.");
        Assert.Equal(
            PhysicalDisplayOutputMode.SdrSrgb,
            PhysicalDisplayOutput.SelectMode(imaging.OutputMode, physicalCapabilities));
        Assert.Equal(RhiDisplayOutputMode.SdrSrgb, device.ActualDisplayOutputMode);
        Assert.True(rhiCapabilities.SupportsSdrSrgb);
        Assert.False(rhiCapabilities.SupportsHdr10Pq);

        AssetHandle<AibouMesh> patchMesh = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(0.72f, 1.05f));
        Vector4[] patchColors =
        [
            new(0.20f, 0.40f, 0.60f, 1f),
            new(0.40f, 0.30f, 0.15f, 1f),
            new(0.60f, 0.70f, 0.35f, 1f),
            new(0.80f, 0.55f, 0.25f, 1f)
        ];
        float[] patchPositions = [-1.35f, -0.45f, 0.45f, 1.35f];
        for (int i = 0; i < patchColors.Length; i++)
        {
            AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
            {
                Name = $"PhysicalColorCalibrationPatch{i}",
                ShadingModel = MaterialShadingModel.Unlit,
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = patchColors[i]
                }
            });
            renderer.Scene.AddInstance(
                patchMesh,
                material,
                Matrix4x4.CreateTranslation(patchPositions[i], 0f, 0f));
        }

        host.RunFrames(3);
        Half[] sceneLinear = PrismGpuFixture.Capture(renderer, host).ToArray();
        float[] cpuDisplay = new float[sceneLinear.Length];
        for (int i = 0; i < sceneLinear.Length; i++)
        {
            cpuDisplay[i] = (float)sceneLinear[i];
        }
        PhysicalColorPipeline.TransformRgba(
            cpuDisplay,
            Width,
            Height,
            imaging,
            PhysicalDisplayOutputMode.SdrSrgb,
            imaging.DisplayCalibration,
            encodeOutputSignal: true);

        Assert.True(
            GameTestVisualCapture.TryCaptureBackBuffer(device, out GameTestFrameCapture? captured) &&
            captured is not null,
            $"{backend}: headless SDR backbuffer readback was unavailable.");
        GameTestFrameCapture exported = captured!;
        if (!string.IsNullOrWhiteSpace(captureRoot))
        {
            Directory.CreateDirectory(captureRoot);
            string outputPath = Path.Combine(captureRoot, $"physical-color-{backend}.png");
            exported.SavePng(outputPath);
            exported = GameTestFrameCapture.LoadPng(outputPath);
        }
        Assert.Equal((uint)Width, exported.Width);
        Assert.Equal((uint)Height, exported.Height);

        for (int i = 0; i < patchPositions.Length; i++)
        {
            (int x, int y) = MaterialShaderE2ETests.ProjectWorldToPixel(
                renderer.Scene.Camera,
                new Vector3(patchPositions[i], 0f, 0f),
                (uint)Width,
                (uint)Height);
            int offset = checked((y * Width + x) * 4);
            Assert.True(sceneLinear[offset] > (Half)0f,
                $"{backend}: calibration patch {i} was not visible at ({x},{y}).");
            Assert.True(Math.Abs(cpuDisplay[offset] - (float)sceneLinear[offset]) > 0.05f,
                $"{backend}: the non-identity display LUT did not materially transform patch {i}.");
            for (int channel = 0; channel < 3; channel++)
            {
                float expected = Math.Clamp(cpuDisplay[offset + channel], 0f, 1f) * 255f;
                byte actual = exported.RgbaPixels[offset + channel];
                Assert.InRange(
                    Math.Abs(actual - expected),
                    0f,
                    8f);
            }
        }

        _output.WriteLine(
            $"{backend}: requested HDR10, actual headless mode {device.ActualDisplayOutputMode}; " +
            "CPU/GPU grade and display LUT patch comparison passed.");
    }
}
