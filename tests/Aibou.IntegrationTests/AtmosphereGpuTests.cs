using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed partial class AtmosphereGpuTests(ITestOutputHelper output)
{
    private const uint Width = 48;
    private const uint Height = 32;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void Atmosphere_DayNightHistoryCloudMotionCameraCutAndVolumeAbsorption(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = CreateHost(backend);
        host.Start();

        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        RenderScene scene = renderer.Scene;
        var atmosphere = scene.Atmosphere;
        atmosphere.Enabled = true;
        atmosphere.HistoryWeight = 0.85f;
        atmosphere.FogExtinction = 0.00008f;
        atmosphere.FogScaleHeight = 8000f;
        atmosphere.CloudCoverage = 0.82f;
        atmosphere.CloudBase = 1200f;
        atmosphere.CloudThickness = 1800f;
        atmosphere.CloudScale = 650f;
        atmosphere.CloudExtinction = 0.0008f;
        atmosphere.Steps = 32;
        atmosphere.MaxDistance = 12000f;
        atmosphere.SolarLux = 120000f;
        atmosphere.NightNits = 0.002f;
        atmosphere.Wind = Vector3.Zero;
        scene.Sky.SkyIntensity = 0f;
        scene.Sky.IblIntensity = 0f;
        scene.Exposure = 1f;
        scene.VignetteStrength = 0f;
        scene.Camera = CreateUpwardCamera(Vector3.UnitY);

        SolarClock.Apply(scene, 12f, 34f, 172);
        Half[] day = CaptureAfterFrames(renderer, host, 16);
        Half[] steadyDay = CaptureFrame(renderer, host);
        double dayMean = MeanLuminance(day);
        double dayRepeatDelta = TemporalDelta(day, steadyDay);

        SolarClock.Apply(scene, 4.8f, 34f, 172);
        Half[] twilight = CaptureAfterFrames(renderer, host, 16);
        SolarClock.Apply(scene, 0f, 34f, 172);
        Half[] night = CaptureAfterFrames(renderer, host, 16);
        double twilightMean = MeanLuminance(twilight);
        double nightMean = MeanLuminance(night);

        Assert.True(dayMean > twilightMean && twilightMean > nightMean,
            $"{backend}: expected day > twilight > night radiance; got {dayMean:G5}, {twilightMean:G5}, {nightMean:G5}.");
        Assert.True(dayRepeatDelta <= Math.Max(0.001d, dayMean * 0.01d),
            $"{backend}: unchanged atmosphere should converge; repeated-frame delta was {dayRepeatDelta:G5}.");

        atmosphere.CloudCoverage = 0f;
        atmosphere.FogExtinction = 0f;
        double[] dawn = new double[41];
        double peakLag = 0;
        for (int run = 0; run < 2; run++)
        {
            scene.ResetMotionHistory();
            atmosphere.HistoryWeight = run == 0 ? 0f : 0.85f;
            for (int step = 0; step < dawn.Length; step++)
            {
                SolarClock.Apply(scene, 4.2f + step * 0.04f, 34f, 172);
                double luma = MeanLuminance(CaptureFrame(renderer, host));
                if (run == 0)
                {
                    dawn[step] = luma;
                }
                else
                {
                    peakLag = Math.Max(peakLag, Math.Abs(dawn[step] - luma));
                }
            }
        }
        Assert.True(dawn[^1] > dawn[0] * 100);
        Assert.InRange(peakLag / dawn[^1], 0, 0.05);

        SolarClock.Apply(scene, 12f, 34f, 172);
        atmosphere.FogExtinction = 0.00008f;
        Half[] beforeCut = CaptureAfterFrames(renderer, host, 16);
        scene.Camera = CreateUpwardCamera(Vector3.UnitX);
        scene.ResetMotionHistory();
        Half[] firstCutFrame = CaptureFrame(renderer, host);
        double firstCutDelta = TemporalDelta(beforeCut, firstCutFrame);
        Half[] afterCut = CaptureAfterFrames(renderer, host, 15);
        Half[] steadyAfterCut = CaptureFrame(renderer, host);
        double cutDelta = TemporalDelta(beforeCut, afterCut);
        double cutRepeatDelta = TemporalDelta(afterCut, steadyAfterCut);
        Assert.True(firstCutDelta > 0.0001d && cutDelta > 0.0001d,
            $"{backend}: the first frame after a camera cut should render a distinct atmosphere image; " +
            $"first-frame delta={firstCutDelta:G5}, settled delta={cutDelta:G5}.");
        Assert.True(cutRepeatDelta <= Math.Max(0.001d, MeanLuminance(steadyAfterCut) * 0.01d),
            $"{backend}: the atmosphere should stabilize after the camera cut; delta was {cutRepeatDelta:G5}.");

        scene.Camera = CreateUpwardCamera(Vector3.UnitY);
        atmosphere.CloudCoverage = 0.82f;
        atmosphere.Wind = Vector3.Zero;
        Half[] stillClouds = CaptureAfterFrames(renderer, host, 16);
        atmosphere.Wind = new Vector3(1200f, 0f, 400f);
        Half[] movingClouds = CaptureAfterFrames(renderer, host, 12);
        double cloudMotionDelta = TemporalDelta(stillClouds, movingClouds);
        int cloudMotionPixels = PrismGpuFixture.CountChangedPixels(stillClouds, movingClouds, 0.001f);
        Assert.True(cloudMotionDelta > 0.0001d && cloudMotionPixels > 0,
            $"{backend}: cloud wind should change the sky; mean delta={cloudMotionDelta:G5}, pixels={cloudMotionPixels}.");

        atmosphere.CloudCoverage = 0f;
        atmosphere.Wind = Vector3.Zero;
        atmosphere.FogExtinction = 0f;
        atmosphere.HistoryWeight = 0f;
        atmosphere.Volumes.Clear();
        Half[] clearVolumeControl = CaptureAfterFrames(renderer, host, 16);
        const float extinction = 0.002f;
        const float volumePathLength = 200f;
        atmosphere.Volumes.Add(new AtmosphereVolume(
            new Vector3(0f, 500f, 0f),
            new Vector3(5000f, volumePathLength * 0.5f, 5000f),
            extinction,
            Vector3.Zero,
            Edge: 0f,
            NoiseScale: 0f,
            NoiseAmount: 0f));
        Half[] absorbingVolume = CaptureAfterFrames(renderer, host, 16);
        double controlMean = MeanLuminance(clearVolumeControl);
        double absorbedMean = MeanLuminance(absorbingVolume);
        Assert.True(controlMean > 0d, $"{backend}: the clear atmosphere control must have positive radiance.");
        int center = (int)((Height / 2 * Width + Width / 2) * 4);
        double measuredTransmittance = (float)absorbingVolume[center] / (float)clearVolumeControl[center];
        double slope = Math.Tan(scene.Camera.FovYRadians / 2) / Height;
        double expectedTransmittance = Math.Exp(-extinction * volumePathLength * Math.Sqrt(1 + 2 * slope * slope));
        Assert.InRange(Math.Abs(measuredTransmittance - expectedTransmittance), 0d, 0.002d);

        atmosphere.Volumes[0] = new AtmosphereVolume(
            new Vector3(0f, 500f, 0f),
            new Vector3(5000f, volumePathLength * 0.5f, 5000f),
            extinction * 2f,
            Vector3.Zero,
            Edge: 0f,
            NoiseScale: 0f,
            NoiseAmount: 0f);
        Half[] editedAbsorption = CaptureAfterFrames(renderer, host, 16);
        double editedMean = MeanLuminance(editedAbsorption);
        Assert.True(editedMean < absorbedMean,
            $"{backend}: increasing black-volume extinction should reduce radiance; {absorbedMean:G5} -> {editedMean:G5}.");

        atmosphere.Volumes[0] = atmosphere.Volumes[0] with { NoiseScale = 6f, NoiseAmount = 0.8f };
        Half[] heterogeneous = CaptureFrame(renderer, host);
        Assert.True(PrismGpuFixture.CountChangedPixels(heterogeneous, editedAbsorption, 0.01f) > Width * Height / 2);

        // The overhead panel is outside the camera frustum but shadows the air along the view ray.
        atmosphere.Volumes.Clear();
        atmosphere.MaxDistance = 10f;
        atmosphere.FogExtinction = 0.18f;
        atmosphere.Anisotropy = 0f;
        scene.Camera = CreateUpwardCamera(-Vector3.UnitZ);
        scene.Camera.Up = Vector3.UnitY;
        scene.Camera.FarPlane = 50f;
        SolarClock.Apply(scene, 12f, 25f, 172);
        var content = host.Services.GetRequiredService<ContentManager>();
        var panel = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(8f, 8f));
        var material = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Shaft blocker",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness
        });
        scene.AddInstance(panel, material, Matrix4x4.CreateRotationX(-MathF.PI / 2) *
            Matrix4x4.CreateTranslation(0, 7, -5));
        scene.SunLight.CastsShadows = false;
        Half[] open = CaptureFrame(renderer, host);
        scene.SunLight.CastsShadows = true;
        Half[] shadow = CaptureFrame(renderer, host);
        double shaftRatio = (float)shadow[center] / (float)open[center];
        Assert.InRange(shaftRatio, 0d, 0.92d);
        if (host.Services.GetRequiredService<IRhiDevice>() is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }

        output.WriteLine(
            $"{backend}: day/twilight/night mean={dayMean:G5}/{twilightMean:G5}/{nightMean:G5}, " +
            $"stable delta={dayRepeatDelta:G4}, dawn lag={peakLag / dawn[^1]:P3}, camera-cut first/settled delta={firstCutDelta:G4}/{cutDelta:G4}, " +
            $"cloud-motion delta={cloudMotionDelta:G4} ({cloudMotionPixels} pixels), " +
            $"Beer-Lambert transmittance={measuredTransmittance:G4} (expected {expectedTransmittance:G4}), shaft ratio={shaftRatio:G4}.");
    }

    private static IAibouHost CreateHost(string backend, bool dynamicLighting = false)
    {
        AibouHostBuilder builder = AibouHostBuilder.Create();
        if (backend == "d3d12")
        {
            builder.UseD3D12Rhi(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.AdapterPreference = RhiAdapterPreference.Default;
            });
        }
        else
        {
            builder.UseVulkanRhi(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.EnableValidation = true;
            });
        }

        return builder
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Width;
                options.Height = Height;
                options.EnableAtmosphere = true;
                options.EnableDynamicLighting = dynamicLighting;
                options.EnableSky = false;
                options.EnableTaa = false;
                options.EnableTemporalJitter = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
                options.ClearColor = new Color4(0f, 0f, 0f, 1f);
            })
            .Build();
    }

    private static CameraState CreateUpwardCamera(Vector3 direction)
    {
        CameraState camera = CameraState.CreateDefault(Width, Height);
        camera.Position = Vector3.Zero;
        camera.Target = Vector3.Normalize(direction);
        camera.Up = Vector3.UnitZ;
        camera.FovYRadians = MathF.PI / 3f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 20000f;
        camera.ViewportWidth = Width;
        camera.ViewportHeight = Height;
        return camera;
    }

    private static Half[] CaptureAfterFrames(RendererSubsystem renderer, IAibouHost host, int warmupFrames)
    {
        host.RunFrames(warmupFrames);
        return CaptureFrame(renderer, host);
    }

    private static Half[] CaptureFrame(RendererSubsystem renderer, IAibouHost host)
    {
        Half[] pixels = PrismGpuFixture.Capture(renderer, host).ToArray();
        for (int i = 0; i < pixels.Length; i++)
        {
            float value = (float)pixels[i];
            Assert.True(float.IsFinite(value), $"HDR readback contained an invalid value at channel {i}.");
            if ((i & 3) != 3)
            {
                Assert.True(value >= 0f, $"HDR readback contained negative radiance at channel {i}: {value}.");
            }
        }

        return pixels;
    }

    private static double MeanLuminance(ReadOnlySpan<Half> rgba)
    {
        double sum = 0d;
        int pixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            double luminance = 0.2126d * (float)rgba[i]
                + 0.7152d * (float)rgba[i + 1]
                + 0.0722d * (float)rgba[i + 2];
            Assert.True(double.IsFinite(luminance) && luminance >= 0d,
                $"HDR readback contained invalid radiance at pixel {pixels}: {luminance}.");
            sum += luminance;
            pixels++;
        }

        return sum / pixels;
    }

    private static double TemporalDelta(ReadOnlySpan<Half> previous, ReadOnlySpan<Half> current)
    {
        Assert.Equal(previous.Length, current.Length);
        double sum = 0d;
        int channels = 0;
        for (int i = 0; i < previous.Length; i += 4)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                float before = (float)previous[i + channel];
                float after = (float)current[i + channel];
                Assert.True(float.IsFinite(before) && float.IsFinite(after),
                    $"HDR readback contained an invalid value at channel {i + channel}.");
                sum += Math.Abs(after - before);
                channels++;
            }
        }

        return sum / channels;
    }
}
