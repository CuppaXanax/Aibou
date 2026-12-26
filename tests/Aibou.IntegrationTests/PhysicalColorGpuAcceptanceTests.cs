using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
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
    public void HeadlessHdrRequestUsesActualSdrAndDisplayLutMatchesCpuWithPngCapture(string backend)
    {
        string? captureRoot = Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES");
        if (string.IsNullOrWhiteSpace(captureRoot))
        {
            throw Xunit.Sdk.SkipException.ForSkip(
                "Set AIBOU_CREATIVE_CAPTURES to save the native physical-color PNG evidence.");
        }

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
        renderer.Scene.Imaging = imaging;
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

        string outputPath = Path.Combine(
            Path.GetFullPath(captureRoot),
            $"physical-color-{backend}.png");
        Assert.True(
            GameTestVisualCapture.TryCaptureBackBuffer(device, out GameTestFrameCapture? captured) &&
            captured is not null,
            $"{backend}: headless SDR backbuffer readback was unavailable.");
        captured!.SavePng(outputPath);
        GameTestFrameCapture exported = GameTestFrameCapture.LoadPng(outputPath);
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
            $"CPU/GPU LUT patch comparison passed and exported {outputPath}.");
    }
}
