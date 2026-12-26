using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Outdoors;
using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed partial class AtmosphereGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void TerrainMeadow_BiomesScatterWindAndTileTraversal(string backend)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        const uint width = 320, height = 180;
        var wind = new TerrainWind();
        using var host = PrismGpuFixture.CreateHost(backend, width, height, options =>
        {
            options.EnableAtmosphere = true;
            options.EnableSky = false;
            options.EnableClusteredLighting = false;
        }, builder => builder.AddSingleton<IDeformationProvider>(wind));
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var scene = renderer.Scene;
        scene.Camera = CameraState.CreateDefault(width, height);
        scene.Camera.Position = new(8, 4.5f, 13);
        scene.Camera.Target = new(8, 0, 3);
        scene.Camera.FarPlane = 80;
        scene.Atmosphere.Enabled = true;
        scene.Atmosphere.HistoryWeight = 0;
        scene.Atmosphere.CloudCoverage = 0;
        scene.Atmosphere.FogExtinction = 0.002f;
        SolarClock.Apply(scene, 15, 40, 172);
        scene.SunLight.CastsShadows = false;

        AssetHandle<AibouMaterial> Surface(string name, Vector3 color) =>
            content.RegisterMaterial(new AibouMaterial
            {
                Name = name,
                ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
                Scalars = { [MaterialParameterNames.Roughness] = 0.83f },
                Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(color, 1) }
            });
        var soil = Surface("Ochre trail", new(0.52f, 0.27f, 0.09f));
        var moss = Surface("Moss", new(0.12f, 0.27f, 0.04f));
        var leaf = Surface("Meadow", new(0.25f, 0.55f, 0.04f));
        static bool Meadow(TerrainSample s) => Math.Abs(s.X - 8 - Math.Sin(s.Z * 0.5)) > 1.25;
        var recipe = new TerrainRecipe((x, _) => (float)Math.Cos(x * 0.4), soil)
            .Noise(11, 0.85f, 100).Noise(4, 0.25f, 22)
            .Paint(moss, Meadow)
            .Scatter(OutdoorFoliage.CreatePlant(123), leaf, 280, 45, s => Meadow(s) ? 1 : 0, 0.6f, 1.2f, 0.45f);
        using var stream = new TerrainStream(recipe, content, scene, 16, 32, 1, 1);
        Assert.Equal(9, stream.Update());
        var instances = scene.GetInstancesSpan().ToArray();
        foreach (var item in instances.Where(i => i.Material == leaf))
        {
            Assert.True(scene.SetViewMask(item.Id, 0));
        }
        Half[] ground = CaptureAfterFrames(renderer, host, 2);
        foreach (var item in instances.Where(i => i.Material == moss))
        {
            Assert.True(scene.SetMaterial(item.Id, soil));
        }
        Half[] plain = CaptureFrame(renderer, host);
        Assert.True(PrismGpuFixture.CountChangedPixels(plain, ground, 0.1f) > width * height / 5);
        foreach (var item in instances.Where(i => i.Material == moss))
        {
            Assert.True(scene.SetMaterial(item.Id, moss));
        }
        foreach (var item in instances.Where(i => i.Material == leaf))
        {
            Assert.True(scene.SetViewMask(item.Id, uint.MaxValue));
        }
        Half[] still = CaptureFrame(renderer, host);
        Assert.True(PrismGpuFixture.CountChangedPixels(ground, still, 0.1f) > 500);
        wind.Advance(1.25);
        Half[] breeze = CaptureFrame(renderer, host);
        int moving = PrismGpuFixture.CountChangedPixels(still, breeze, 0.1f);
        Assert.True(moving > 250, $"Only {moving} pixels responded to wind.");
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            var display = new PhysicalImagingSettings { FNumber = 11, ExposureTimeSeconds = 1d / 125 };
            byte[] pixels = display.TransformForPng(breeze, (int)width, (int)height);
            new GameTestFrameCapture(width, height, pixels)
                .SavePng(Path.Combine(directory, $"terrain-{backend}-meadow.png"));
        }
        scene.Camera.Position -= 16 * Vector3.UnitZ;
        scene.Camera.Target -= 16 * Vector3.UnitZ;
        Assert.Equal(5, stream.Update());
        Half[] nextTile = CaptureAfterFrames(renderer, host, 2);
        Assert.True(PrismGpuFixture.CountChangedPixels(breeze, nextTile, 0.1f) > width * height / 4);
        stream.Dispose();
        Assert.Equal(0, scene.ActiveInstanceCount);
        if (host.Services.GetRequiredService<IRhiDevice>() is VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }
}
