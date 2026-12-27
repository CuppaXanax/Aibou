using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed partial class AtmosphereGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void SolarMedia_ThinCloudsShadowFogAndRespectOpaqueDepth(string backend)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        const uint width = 320, height = 180;
        using var host = PrismGpuFixture.CreateHost(backend, width, height, options =>
        {
            options.EnableAtmosphere = true;
            options.EnableSky = false;
            options.EnableClusteredLighting = false;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var scene = renderer.Scene;
        scene.Camera = CameraState.CreateDefault(width, height);
        scene.Camera.Position = Vector3.Zero;
        scene.Camera.Target = Vector3.Normalize(new Vector3(-1f, 0.55f, -0.25f));
        scene.Camera.Up = Vector3.UnitY;
        scene.Camera.FovYRadians = MathF.PI / 3f;
        scene.Camera.FarPlane = 20000f;
        scene.SunLight.CastsShadows = false;
        var air = scene.Atmosphere;
        air.Enabled = true;
        air.HistoryWeight = 0f;
        air.Wind = Vector3.Zero;
        air.Steps = 1;
        air.CloudSteps = 12;
        air.CloudLightSteps = 4;
        air.CloudBase = 1000f;
        air.CloudThickness = 25f;
        air.CloudExtinction = 0.12f;
        SolarClock.Apply(scene, 0f, 30f, 172);
        double night = MeanLuminance(CaptureAfterFrames(renderer, host, 2));
        SolarClock.Apply(scene, 16f, 30f, 172);
        Half[] sky = CaptureFrame(renderer, host);
        Assert.True(MeanLuminance(sky) > 1000d * night);
        air.CloudCoverage = 0.85f;
        Half[] clouds = CaptureFrame(renderer, host);
        int changed = PrismGpuFixture.CountChangedPixels(sky, clouds, 1f);
        Assert.True(changed > width * height / 4, $"Thin cloud layer changed only {changed} pixels.");
        air.FogExtinction = 0.00035f;
        air.Steps = 16;
        Half[] hazy = CaptureFrame(renderer, host);
        Assert.True(TemporalDelta(clouds, hazy) > 1d);
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            var display = new PhysicalImagingSettings { FNumber = 11d, ExposureTimeSeconds = 1d / 125d };
            byte[] pixels = display.TransformForPng(hazy, (int)width, (int)height);
            new GameTestFrameCapture(width, height, pixels).SavePng(Path.Combine(directory, $"atmosphere-{backend}-solar-media.png"));
        }

        // A white card ten metres away isolates transmittance and direct in-scattering from the sky.
        var content = host.Services.GetRequiredService<ContentManager>();
        var quad = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(16f, 16f));
        var white = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Atmosphere depth control",
            ShadingModel = MaterialShadingModel.Unlit,
            DoubleSided = true,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One }
        });
        scene.AddInstance(quad, white, Matrix4x4.CreateTranslation(0, 0, -10));
        scene.Camera.Target = -Vector3.UnitZ;
        scene.ResetMotionHistory();
        SolarClock.Apply(scene, 12f, 25f, 172);
        const int center = (int)((height / 2 * width + width / 2) * 4);
        float Red() => (float)CaptureFrame(renderer, host)[center];
        air.CloudCoverage = 1f;
        air.FogExtinction = 0f;
        float card = Red();
        Assert.InRange(card, 0.9f, 1.1f);
        air.FogExtinction = 0.1f;
        air.FogAlbedo = Vector3.Zero;
        float absorbed = Red();
        Assert.InRange(absorbed / card, 0.365f, 0.371f);
        air.FogAlbedo = Vector3.One;
        air.Anisotropy = 0f;
        air.SkyScatterStrength = 0f;
        air.CloudLightSteps = 0;
        float open = Red();
        air.CloudLightSteps = 8;
        float shadowed = Red();
        Assert.True(open > 100f && shadowed < open * 0.95f, $"Cloud shadow: {open} -> {shadowed}");
        scene.SunLight.Intensity = 0f;
        float dark = Red();
        Assert.InRange(dark - absorbed, -0.002f, 0.005f);
        air.SkyScatterStrength = 1f;
        Assert.True(Red() > dark + 1f);
        output.WriteLine($"{backend}: cloud pixels={changed}, T={absorbed / card:G4}, cloud shadow ratio={shadowed / open:G4}");
        if (host.Services.GetRequiredService<IRHIDevice>() is VulkanRHIDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }
}
