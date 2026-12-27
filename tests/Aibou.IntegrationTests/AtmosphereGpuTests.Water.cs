using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Outdoors;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed partial class AtmosphereGpuTests
{
    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void WaterSurface_DisplacesShoreAndAttenuatesBed(string backend)
    {
        var (available, detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        const uint width = 320, height = 180;
        using var host = PrismGpuFixture.CreateHost(backend, width, height, options =>
        {
            options.EnableSky = false;
            options.EnableClusteredLighting = false;
        });
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var scene = renderer.Scene;
        scene.Camera = CameraState.CreateDefault(width, height);
        scene.Camera.Position = new Vector3(0, 8, 7);
        scene.Camera.Target = Vector3.Zero;
        scene.Camera.Up = Vector3.UnitY;
        scene.Camera.FovYRadians = MathF.PI / 3f;
        scene.SunLight.CastsShadows = false;
        scene.SunLight.Direction = Vector3.Normalize(new Vector3(0.3f, -1f, 0.7f));
        scene.SunLight.Intensity = 2f;

        static float Bed(double x, double z) => (float)(-0.4 * (x + 4) + 0.45 * Math.Sin(z));
        var origin = Matrix4x4.CreateTranslation(-24, 0, -24);
        var beach = content.RegisterMesh(OutdoorTerrain.CreateTile(-24, -24, 48, 96, Bed));
        var sand = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Sand",
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.75f, 0.49f, 0.22f, 1f) }
        });
        scene.AddInstance(beach, sand, origin);
        var sea = new WaterSurface().WithWaves(1.25f, 0f).WithFoam(0.65f, Vector3.One);
        var grid = content.RegisterMesh(sea.CreateTile(-24, -24, 48, 96, 0, Bed));
        Half[] Render(string name, WaterSurface recipe)
        {
            var material = content.RegisterMaterial(recipe.CreateMaterial(name));
            uint id = scene.AddInstance(grid, material, origin);
            var image = CaptureAfterFrames(renderer, host, 2);
            Assert.True(scene.RemoveInstance(id));
            return image;
        }

        var flat = sea.WithWaves(0f);
        var clear = flat.WithFoam(0f, Vector3.One);
        var shallow = Render("Clear lagoon", clear.WithOptics(new(0.21f, 0.65f, 0.56f), new(0.01f, 0.09f, 0.16f), 0.01f));
        var deep = Render("Deep lagoon", clear);
        Assert.True(MeanLuminance(shallow) > MeanLuminance(deep) * 1.15);
        var foamy = Render("Shoreline", flat);
        int foamPixels = PrismGpuFixture.CountChangedPixels(deep, foamy, 0.1f);
        Assert.InRange(foamPixels, 200, (int)(width * height / 4));
        var swell = Render("Swell", sea);
        // Sand is the only red-dominant surface: a normal-only effect cannot move its silhouette.
        static bool IsSand(Half[] frame, int i) => (float)frame[i] - (float)frame[i + 2] > 0.3f;
        int displaced = 0;
        for (int i = 0; i < swell.Length; i += 4)
        {
            if (IsSand(foamy, i) != IsSand(swell, i))
            {
                displaced++;
            }
        }
        Assert.True(displaced > 100, $"Only {displaced} pixels changed sides of the waterline.");
        output.WriteLine($"{backend}: foam={foamPixels}, displaced={displaced}");
        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            var display = new PhysicalImagingSettings
            {
                ExposureSource = PhysicalExposureSource.Legacy, DisplayTransform = PhysicalDisplayTransform.AgX
            };
            byte[] pixels = display.TransformForPng(swell, (int)width, (int)height);
            new GameTestFrameCapture(width, height, pixels).SavePng(Path.Combine(directory, $"water-{backend}-shore.png"));
        }
        if (host.Services.GetRequiredService<IRHIDevice>() is VulkanRHIDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }
}
