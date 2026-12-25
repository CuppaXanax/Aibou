using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Dynamic;
using Aibou.Rendering.Rays;
using Aibou.Rendering.Reference;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class DynamicLightingGpuTests(ITestOutputHelper output)
{
    private const uint Width = 64;
    private const uint Height = 64;
    private const uint ReceiverMaterial = 1;
    private const uint GlassMaterial = 2;

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void DefaultRendererReadsBackPerViewDynamicLightingAndGlassCoverage(string backend)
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
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();
        scene.Camera = CreateCamera();
        scene.SunLight.Intensity = 0f;
        scene.Sky.SkyIntensity = 0f;
        scene.Sky.IblIntensity = 0f;
        scene.Exposure = 1f;
        scene.VignetteStrength = 0f;

        AssetHandle<AibouMaterial> backdrop = content.RegisterMaterial(new AibouMaterial
        {
            Name = $"DynamicLightingBackdrop-{backend}",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.7f, 0.7f, 0.7f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.03f, 0.03f, 0.03f, 1f)
            }
        });
        var quad = MaterialShaderE2ETests.CreateVerticalQuad(2f, 2f);
        foreach (ref var vertex in quad.Vertices.AsSpan())
        {
            vertex.Color = Vector4.One;
        }
        AssetHandle<AibouMesh> receiverMesh = content.RegisterMesh(quad);
        scene.AddInstance(receiverMesh, backdrop, Matrix4x4.Identity);

        using var lighting = new DynamicLightingRenderer(32, 32);
        var snapshot = new RaySceneSnapshot();
        snapshot.Extract(scene, content);
        PathScene opaque = PathSceneFactory.FromSnapshot(snapshot, content, [], Vector3.Zero);
        lighting.SetScene(opaque, [CreateLight(0.35f)]);
        scene.SetDynamicLighting(0, lighting);

        try
        {
            Assert.True(renderer.Options.EnableDynamicLighting);
            Assert.True(lighting.Width < renderer.Options.Width && lighting.Height < renderer.Options.Height);

            host.RunFrames(2);
            device.WaitIdle();
            byte[] initial = ReadBackbuffer(device, out uint readbackWidth, out uint readbackHeight);
            Assert.Equal(Width, readbackWidth);
            Assert.Equal(Height, readbackHeight);
            Assert.Contains(renderer.RenderGraphPasses, pass => pass.Name == "DynamicLightingPass");
            Assert.True(lighting.HistoryAccepted > 0, "The default graph did not render and reuse dynamic-lighting history.");

            lighting.SetScene(opaque, [CreateLight(1.8f)]);
            host.RunFrames(2);
            device.WaitIdle();
            byte[] brighter = ReadBackbuffer(device, out _, out _);
            int lightEditPixels = CountChangedPixels(initial, brighter, xMin: 16, xMax: 47, yMin: 16, yMax: 47);
            Assert.True(lightEditPixels >= 16,
                $"Editing the path-scene light should change visible receiver pixels; changed {lightEditPixels}.");
            Assert.True(MeanLuminance(brighter, 16, 47, 16, 47) >
                        MeanLuminance(initial, 16, 47, 16, 47) + 3f,
                "Increasing the path-scene light did not brighten the raster-matched receiver.");

            PathScene glassScene = CreateGlassScene();
            lighting.SetScene(
                glassScene,
                [CreateLight(1.8f)],
                surfaces: [new DynamicSurface(GlassMaterial, Opacity: 0.8f)]);
            host.RunFrames(2);
            device.WaitIdle();
            byte[] glass = ReadBackbuffer(device, out _, out _);

            int glassPixels = CountChangedPixels(brighter, glass, xMin: 16, xMax: 47, yMin: 16, yMax: 47);
            Assert.True(glassPixels >= 16,
                $"The nearer translucent surface did not alter receiver pixels; changed {glassPixels}.");
            Assert.True(MeanLuminance(glass, 1, 5, 1, 5) > 3f,
                "Dynamic glass coverage should contribute radiance over raster sky with no depth.");

            List<RayTriangle> behind = [];
            AddPlane(behind, 3, GlassMaterial, -1f, 12f, 12f);
            lighting.SetScene(new PathScene(behind.ToArray(),
                [new PathMaterial(GlassMaterial, Vector3.Zero, Emission: new Vector3(5f))], Vector3.Zero),
                surfaces: [new DynamicSurface(GlassMaterial, Opacity: 0.8f)]);
            host.RunFrames(2);
            device.WaitIdle();
            byte[] occluded = ReadBackbuffer(device, out _, out _);
            scene.SetDynamicLighting(0, null);
            host.RunFrames(2);
            device.WaitIdle();
            byte[] raster = ReadBackbuffer(device, out _, out _);
            Assert.Equal(0, CountChangedPixels(raster, occluded, 16, 47, 16, 47));
            Assert.True(MeanLuminance(occluded, 1, 5, 1, 5) > MeanLuminance(raster, 1, 5, 1, 5) + 20f);

            if (device is VulkanRhiDevice vulkan)
            {
                Assert.Equal(0, vulkan.ValidationErrorCount);
            }

            output.WriteLine(
                $"{backend}: graph frames rendered, light edit changed {lightEditPixels} center pixels, " +
                $"glass changed {glassPixels} center pixels and covered the sky probe; " +
                "occluded glass left the raster receiver unchanged.");
        }
        finally
        {
            scene.SetDynamicLighting(0, null);
        }
    }

    private static IAibouHost CreateHost(string backend)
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
                options.EnableTemporalJitter = false;
                options.EnableTaa = false;
                options.EnableSky = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
                options.EnableDynamicLighting = true;
                options.MaxShadowedSpotLights = 0;
                options.ClearColor = new Color4(0f, 0f, 0f);
            })
            .Build();
    }

    private static CameraState CreateCamera()
    {
        CameraState camera = CameraState.CreateDefault(Width, Height);
        camera.Position = new Vector3(0f, 0f, 3f);
        camera.Target = Vector3.Zero;
        camera.Up = Vector3.UnitY;
        camera.FovYRadians = MathF.PI / 3f;
        camera.NearPlane = 0.05f;
        camera.FarPlane = 20f;
        camera.ViewportWidth = Width;
        camera.ViewportHeight = Height;
        return camera;
    }

    private static PointLight CreateLight(float intensity) =>
        PointLight.Create(new Vector3(0f, 0f, 2.5f), 8f, Vector3.One, intensity);

    private static PathScene CreateGlassScene()
    {
        List<RayTriangle> triangles = [];
        AddPlane(triangles, instanceId: 1, materialId: ReceiverMaterial, z: 0f, halfWidth: 1f, halfHeight: 1f);
        AddPlane(triangles, instanceId: 2, materialId: GlassMaterial, z: 1.2f, halfWidth: 12f, halfHeight: 12f);
        PathMaterial[] materials =
        [
            new(ReceiverMaterial, new Vector3(0.7f), Roughness: 0.8f, Emission: new Vector3(0.03f)),
            new(GlassMaterial, new Vector3(0.8f), Roughness: 0.8f, Emission: new Vector3(0.25f, 0.12f, 0.06f))
        ];
        return new PathScene(triangles.ToArray(), materials, new Vector3(0.01f));
    }

    private static void AddPlane(
        List<RayTriangle> triangles,
        uint instanceId,
        uint materialId,
        float z,
        float halfWidth,
        float halfHeight)
    {
        RayVertex a = Vertex(new Vector3(-halfWidth, -halfHeight, z));
        RayVertex b = Vertex(new Vector3(halfWidth, -halfHeight, z));
        RayVertex c = Vertex(new Vector3(halfWidth, halfHeight, z));
        RayVertex d = Vertex(new Vector3(-halfWidth, halfHeight, z));
        triangles.Add(new RayTriangle(instanceId, 0, a, b, c, new RaySurface(materialId, TwoSided: true)));
        triangles.Add(new RayTriangle(instanceId, 1, a, c, d, new RaySurface(materialId, TwoSided: true)));
    }

    private static RayVertex Vertex(Vector3 position) =>
        new(position, Vector3.UnitZ, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero, Vector4.One);

    private static byte[] ReadBackbuffer(IRhiDevice device, out uint width, out uint height)
    {
        byte[] pixels = new byte[checked((int)(Width * Height * 4))];
        Assert.True(device.TryReadbackTexture2D(device.GetBackBufferTexture(), pixels, out width, out height));
        return pixels;
    }

    private static int CountChangedPixels(
        ReadOnlySpan<byte> before,
        ReadOnlySpan<byte> after,
        int xMin,
        int xMax,
        int yMin,
        int yMax)
    {
        Assert.Equal(before.Length, after.Length);
        int changed = 0;
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                int offset = ((y * (int)Width) + x) * 4;
                if (Math.Max(
                    Math.Abs(before[offset] - after[offset]),
                    Math.Max(
                        Math.Abs(before[offset + 1] - after[offset + 1]),
                        Math.Abs(before[offset + 2] - after[offset + 2]))) >= 4)
                {
                    changed++;
                }
            }
        }

        return changed;
    }

    private static float MeanLuminance(
        ReadOnlySpan<byte> pixels,
        int xMin,
        int xMax,
        int yMin,
        int yMax)
    {
        double sum = 0d;
        int count = 0;
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
            {
                int offset = ((y * (int)Width) + x) * 4;
                sum += (0.2126d * pixels[offset]) + (0.7152d * pixels[offset + 1]) + (0.0722d * pixels[offset + 2]);
                count++;
            }
        }

        return (float)(sum / count);
    }
}
