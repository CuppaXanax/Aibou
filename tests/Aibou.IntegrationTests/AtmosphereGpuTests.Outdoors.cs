using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Outdoors;
using Aibou.Rendering.Outdoors.Pcg;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Aibou.Vfx;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed partial class AtmosphereGpuTests
{
    [Fact]
    public void D3D12_StreamedPcgCarvedRiverWaterAndFoliageTile()
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend("d3d12");
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        using IAibouHost host = CreateHost("d3d12");
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        scene.Camera = CameraState.CreateDefault(Width, Height);
        scene.Camera.Position = new Vector3(8, 9, 23);
        scene.Camera.Target = new Vector3(8, 0, 8);
        scene.Camera.FarPlane = 100;
        scene.SunLight.CastsShadows = false;
        scene.Exposure = 1f;

        AssetHandle<AibouMaterial> earth = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PCG riverbank",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.28f, 0.2f, 0.12f, 1f) }
        });
        AssetHandle<AibouMaterial> leaves = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PCG foliage",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.14f, 0.46f, 0.09f, 1f) }
        });
        var spline = new PcgSpline([new Vector3(0, 0, 8), new Vector3(16, 0, 8)], catmullRom: true);
        var terrain = new TerrainRecipe((x, z) => (float)(Math.Sin(x * 0.2) * 0.3 + Math.Cos(z * 0.2) * 0.3), earth)
            .CarveSpline(spline, 2f, 1.25f, 3f);
        using var terrainStream = new TerrainStream(terrain, content, scene, 16, 16, 0, 0);
        Assert.Equal(1, terrainStream.Update());

        var waterRecipe = new WaterSurface().WithWaves(0.8f, 0.7f).WithFlow(new Vector2(0.3f, 0f));
        AssetHandle<AibouMaterial> waterMaterial = content.RegisterMaterial(waterRecipe.CreateMaterial("PCG river water"));
        AssetHandle<AibouMesh> waterMesh = content.RegisterMesh(waterRecipe.CreateTile(0, 0, 16, 16, 0, terrain.Height));
        uint water = scene.AddInstance(waterMesh, waterMaterial, Matrix4x4.Identity);
        AssetHandle<AibouMesh> plant = content.RegisterMesh(OutdoorFoliage.CreatePlant(77));
        var graph = new PcgGraph(0xA1B0u).SampleTerrain(3f, PcgSamplingMode.Jittered, 0.65f, 0.4f)
            .ExcludeSpline(spline, 2.5f, 1f).ExcludeWater(0f).PruneOverlap(1f)
            .TransformPoints(alignToNormal: true, normalOffset: 0.025f, minimumScale: 0.8f, maximumScale: 1.4f);
        using var pcgStream = new PcgTileStream(16, 0, graph, scene, plant, leaves, terrain.Height,
            waterDepth: (x, z) => MathF.Max(0f, -terrain.Height(x, z)));
        pcgStream.Update(scene.Camera.Position, scene.Origin);
        Assert.Equal(1, pcgStream.ResidentCount);
        Assert.True(scene.ActiveInstanceCount > 2);

        Half[] image = CaptureAfterFrames(renderer, host, 2);
        Assert.True(MeanLuminance(image) > 0f);
        Assert.True(scene.RemoveInstance(water));
    }

    private sealed class Tile(RenderScene scene, params uint[] ids) : IDisposable
    {
        public void Dispose()
        {
            foreach (uint id in ids)
            {
                Assert.True(scene.RemoveInstance(id));
            }
        }
    }

    [Theory]
    [InlineData("d3d12", 1000000000)]
    [InlineData("vulkan", -1000000000)]
    public void OutdoorTraversal(string backend, int anchor)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip(detail);
        }

        using IAibouHost host = CreateHost(backend, dynamicLighting: true);
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<ContentManager>();
        RenderScene scene = renderer.Scene;
        var controller = new WorldOriginController(8);
        controller.RegisterListener(scene);
        Assert.True(controller.TryRecenter(new Vector3(anchor, 0, -anchor), out _));
        scene.Atmosphere.Enabled = true;
        scene.Atmosphere.HistoryWeight = 0;
        scene.Atmosphere.MaxDistance = 50;
        SolarClock.Apply(scene, 12, 30, 172);
        scene.SunLight.CastsShadows = false;
        scene.Camera = CameraState.CreateDefault(Width, Height);
        scene.Camera.FarPlane = 48;

        var rayMaterials = new List<PathMaterial>();
        AssetHandle<AibouMaterial> Material(string name, Vector3 color, float? waves = null)
        {
            var material = new AibouMaterial
            {
                Name = name,
                ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
                Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(color, 1) },
                Scalars = { ["roughness"] = 0.45f }
            };
            if (waves.HasValue)
            {
                material.Scalars["waterWaveStrength"] = waves.Value;
            }
            var handle = content.RegisterMaterial(material);
            // R5 traces the underlying surface, not the raster-only moving normal.
            rayMaterials.Add(new PathMaterial(handle.Id, color));
            return handle;
        }

        // Periodic river banks let every resident reuse the same GPU mesh handles.
        static float Bank(double x, double z) => (float)Math.Cos(x * Math.Tau / 16);
        var terrain = content.RegisterMesh(OutdoorTerrain.CreateTile(0, 0, 16, 32, Bank));
        var plants = content.RegisterMesh(OutdoorFoliage.CreateTile(0, 0, 16, 128, 42, Bank));
        var patch = content.RegisterMesh(OutdoorDecal.CreatePatch(2, 8, new Vector2(3, 6), 0.1f, 16, Bank, 0.04f));
        var river = content.RegisterMesh(OutdoorTerrain.CreateTile(0, 0, 16, 1, static (_, _) => 0));
        var earth = Material("Bank", new(0.35f, 0.2f, 0.1f));
        var leaf = Material("Reeds", new(0.12f, 0.6f, 0.1f));
        var sand = Material("Sand", new(0.9f, 0.7f, 0.3f));
        var water = Material("River", new(0.01f, 0.15f, 0.24f), 1);
        uint centralRiver = 0;
        using var tiles = new OutdoorTileStream(16, 1, (x, z, p) =>
        {
            Matrix4x4 transform = Matrix4x4.CreateTranslation(p);
            uint surface = scene.AddInstance(river, water, transform);
            if (x == anchor / 16 && z == -anchor / 16)
            {
                centralRiver = surface;
            }
            return new Tile(scene, scene.AddInstance(terrain, earth, transform),
                scene.AddInstance(plants, leaf, transform), surface,
                scene.AddInstance(patch, sand, Matrix4x4.CreateTranslation(p + new Vector3(2, 0, 8))));
        });

        var emitter = new ParticleEmitter(new VfxEmitterDescriptor
        {
            MaxParticles = 4, EmissionRate = 0, Gravity = Vector3.Zero, MinLifetime = 10, MaxLifetime = 10
        });
        controller.RegisterListener(emitter);
        var mote = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.35f, 0.35f));
        uint[] particles = new uint[4];
        for (int i = 0; i < particles.Length; i++)
        {
            particles[i] = scene.AddInstance(mote, sand, Matrix4x4.Identity);
        }

        double worst = 0;
        using var lighting = new DynamicLightingRenderer(12, 8, lightSamples: 1, probeRays: 2);
        var snapshot = new RaySceneSnapshot();
        for (int step = 0; step < 5; step++)
        {
            scene.Camera.Position = new Vector3(step == 0 ? 8 : 0, step == 0 ? 5 : 0, step == 0 ? 14 : -16);
            scene.Camera.Target = scene.Camera.Position + new Vector3(-2, -5, -9);
            tiles.Update(scene.Camera.Position, scene.Origin);
            emitter.Reset();
            emitter.Position = scene.Camera.Position + new Vector3(0, -2, -5);
            emitter.Emit(4);
            emitter.Step(0.25f);
            for (int i = 0; i < particles.Length; i++)
            {
                Assert.True(scene.UpdateTransform(particles[i], Matrix4x4.CreateTranslation(emitter.ActiveParticles[i].Position)));
            }
            Assert.Equal(9, tiles.ResidentCount);
            Assert.Equal(40, scene.ActiveInstanceCount);
            if (step == 0)
            {
                var plain = Material("Control", new(0.01f, 0.15f, 0.24f));
                Assert.True(scene.SetMaterial(centralRiver, plain));
                Half[] control = CaptureAfterFrames(renderer, host, 2);
                Assert.True(scene.SetMaterial(centralRiver, water));
                int changed = PrismGpuFixture.CountChangedPixels(control, CaptureFrame(renderer, host), 0.01f);
                Assert.True(changed > 100, $"Water response changed only {changed} pixels.");
            }
            snapshot.Extract(scene, content);
            Assert.True(snapshot.UnsupportedInstances.IsEmpty);
            lighting.SetScene(PathSceneFactory.Create(snapshot.Triangles, rayMaterials.ToArray(), [], new Vector3(0.01f)));
            scene.SetDynamicLighting(0, lighting);
            Half[] before = CaptureAfterFrames(renderer, host, 2);
            // The GPU reports history availability; the CPU oracle counts accepted reprojections.
            lighting.Render(scene.Camera);
            Assert.True(controller.TryRecenter(scene.Camera.Position, out _));
            tiles.Update(scene.Camera.Position, scene.Origin);
            Half[] after = CaptureFrame(renderer, host);
            Assert.True(lighting.GpuHistoryAvailable);
            lighting.Render(scene.Camera);
            Assert.True(lighting.HistoryAccepted > 0);
            Assert.True(MeanLuminance(before) > 0);
            worst = Math.Max(worst, TemporalDelta(before, after) / MeanLuminance(before));
        }
        Assert.InRange(worst, 0, 0.01);
        scene.SetDynamicLighting(0, null);
        scene.Camera.Position = new Vector3(0, scene.Atmosphere.SeaLevel - 0.5f, 0);
        scene.Camera.Target = scene.Camera.Position - Vector3.UnitZ;
        Half[] dryRiver = CaptureFrame(renderer, host);
        scene.Atmosphere.WaterExtinction = 0.5f;
        Half[] submergedRiver = CaptureFrame(renderer, host);
        Assert.True(PrismGpuFixture.CountChangedPixels(dryRiver, submergedRiver, 0.01f) > Width * Height / 2);
        scene.Atmosphere.WaterExtinction = 0;
        tiles.Dispose();
        Assert.Equal(4, scene.ActiveInstanceCount);
        foreach (uint id in particles)
        {
            Assert.True(scene.RemoveInstance(id));
        }
        Assert.Equal(0, scene.ActiveInstanceCount);
        scene.Camera = CreateUpwardCamera(Vector3.UnitY);
        scene.Camera.Position = new Vector3(0, scene.Atmosphere.SeaLevel - 2, 0);
        scene.Camera.Target = scene.Camera.Position + Vector3.UnitY;
        scene.Atmosphere.WaterRadiance = Vector3.Zero;
        Half[] clear = CaptureFrame(renderer, host);
        scene.Atmosphere.WaterExtinction = 0.5f;
        Half[] wet = CaptureFrame(renderer, host);
        int center = (int)((Height / 2 * Width + Width / 2) * 4);
        double ratio = (float)wet[center] / (float)clear[center];
        Assert.InRange(ratio, 0.366, 0.369);
        output.WriteLine($"{backend}: peak relative shift delta {worst:P4}, underwater transmission {ratio:F5}");
        if (host.Services.GetRequiredService<IRhiDevice>() is VulkanRhiDevice device)
        {
            Assert.Equal(0, device.ValidationErrorCount);
        }
    }
}
