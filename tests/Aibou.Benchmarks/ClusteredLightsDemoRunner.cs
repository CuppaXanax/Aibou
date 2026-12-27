using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Benchmarks;

/// <summary>
/// Interactive Clustered Forward+ lighting showcase: 512 dynamic orbiting point lights + 4 sweeping shadowed spotlights
/// illuminating a pillared metallic gallery with <c>Seed-san.vrm</c>, Karis Bloom, and FXAA.
/// </summary>
public static class ClusteredLightsDemoRunner
{
    public static Task RunBenchmarkAsync(string? tracePath = null)
    {
        Console.WriteLine("=== Aibou Clustered Forward+ (WumboLights) vs. Brute-Force Benchmark (1080p, D3D12) ===");
        Console.WriteLine("Scene: Brushed-steel pillared gallery + Seed-san.vrm + Bloom + FXAA + 4 shadowed spotlights.");
        Console.WriteLine($"{"Mode & Light Count",-34} | {"Lights",6} | {"CPU work",8} | {"GPU avg",8} | {"GPU max",8} | {"FPS",5} | {"Alloc/60f",10}");
        Console.WriteLine(new string('-', 95));

        RunScenario("Brute-Force  |  256 lights", 252, shadowedSpots: 4, clustered: false);
        RunScenario("Clustered+   |  256 lights", 252, shadowedSpots: 4, clustered: true);
        Console.WriteLine(new string('-', 95));
        RunScenario("Brute-Force  |  512 lights", 508, shadowedSpots: 4, clustered: false);
        RunScenario("Clustered+   |  512 lights", 508, shadowedSpots: 4, clustered: true);
        Console.WriteLine(new string('-', 95));
        RunScenario("Brute-Force  | 1024 lights", 1020, shadowedSpots: 4, clustered: false);
        RunScenario("Clustered+   | 1024 lights", 1020, shadowedSpots: 4, clustered: true, printPasses: true, tracePath: tracePath);
        return Task.CompletedTask;
    }

    private static void RunScenario(string label, int pointLightCount, int shadowedSpots, bool clustered, bool printPasses = false, string? tracePath = null)
    {
        const uint width = 1920;
        const uint height = 1080;
        string seedSanPath = Core.BenchmarkAssetResolver.TryFindRepoAsset("Seed-san.vrm") ?? string.Empty;
        var profiler = new FrameProfiler();

        using var host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new DemoAssetProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableClusteredLighting = clustered;
                o.MaxShadowedSpotLights = shadowedSpots;
                o.LocalShadowAtlasSize = 2048;
                o.EnableTemporalJitter = false;
                o.UseGlobalIllumination(false)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddWorld(maxEntities: 2048)
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        renderer.Scene.Tonemap = TonemapMode.Aces;
        renderer.Scene.Exposure = 1.15f;
        renderer.Scene.BloomThreshold = 0.85f;
        renderer.Scene.BloomIntensity = 0.35f;

        var floorMeshH = content.RegisterMesh(CreateBoxMesh("GalleryFloor", 34f, 0.4f, 34f));
        var pillarMeshH = content.RegisterMesh(CreateBoxMesh("GalleryPillar", 0.7f, 4.5f, 0.7f));
        var floorMat = new AibouMaterial { Name = "DarkSlate", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        floorMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.18f, 0.20f, 0.24f, 1f));
        floorMat.SetScalar(MaterialParameterNames.Metallic, 0.25f);
        floorMat.SetScalar(MaterialParameterNames.Roughness, 0.38f);
        var pillarMat = new AibouMaterial { Name = "BrushedSteel", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        pillarMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.55f, 0.58f, 0.65f, 1f));
        pillarMat.SetScalar(MaterialParameterNames.Metallic, 0.75f);
        pillarMat.SetScalar(MaterialParameterNames.Roughness, 0.28f);
        var floorMatH = content.RegisterMaterial(floorMat);
        var pillarMatH = content.RegisterMaterial(pillarMat);

        var floorWorld = Matrix4x4.CreateTranslation(0f, -0.2f, 0f);
        renderer.Scene.AddInstance(floorMeshH, floorMatH, in floorWorld);
        for (int i = 0; i < 16; i++)
        {
            float a = i * (MathF.PI * 2f / 16f);
            float r = (i % 2 == 0) ? 5.5f : 10.5f;
            var m = Matrix4x4.CreateTranslation(MathF.Cos(a) * r, 2.25f, MathF.Sin(a) * r);
            renderer.Scene.AddInstance(pillarMeshH, pillarMatH, in m);
        }

        if (File.Exists(seedSanPath))
        {
            var vrm = content.LoadModelAsync(seedSanPath).GetAwaiter().GetResult();
            var hero = world.Spawn("Hero");
            hero.Position = Vector3.Zero;
            hero.Scale = new Vector3(1.35f);
            hero.Set(RenderModelData.Create(vrm));
        }

        var rng = new Random(42);
        var scene = renderer.Scene;
        scene.PointLightCount = pointLightCount;
        for (int i = 0; i < pointLightCount; i++)
        {
            float radius = 1.8f + (float)Math.Pow(rng.NextDouble(), 0.7) * 14.0f;
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float y = 0.45f + (float)rng.NextDouble() * 3.8f;
            scene.PointLights[i] = new PointLight
            {
                Position = new Vector3(MathF.Cos(angle) * radius, y, MathF.Sin(angle) * radius),
                Color = HsvToRgb((float)i / pointLightCount, 0.85f, 1.0f),
                Intensity = 6.5f,
                Range = 3.2f + (float)rng.NextDouble() * 2.8f
            };
        }

        scene.SpotLightCount = shadowedSpots;
        for (int s = 0; s < shadowedSpots; s++)
        {
            float sa = s * (MathF.PI * 0.5f);
            var sp = new Vector3(MathF.Cos(sa) * 13.0f, 6.5f, MathF.Sin(sa) * 13.0f);
            var aim = new Vector3(MathF.Cos(sa + MathF.PI) * 2.0f, 0.8f, MathF.Sin(sa + MathF.PI) * 2.0f);
            var spot = SpotLight.Create(sp, aim - sp, 28.0f, 0.24f, 0.48f, new Vector3(1f, 0.9f, 0.8f), 42.0f);
            spot.CastShadows = true;
            scene.SpotLights[s] = spot;
        }

        var sun = world.Spawn("Moon");
        var moonLight = DirectionalLightData.CreateDefault();
        moonLight.Color = new Vector3(0.35f, 0.45f, 0.7f);
        moonLight.Intensity = 0.12f;
        sun.Set(moonLight);

        var cam = world.Spawn("MainCam");
        cam.Position = new Vector3(8.5f, 7.0f, 12.5f);
        cam.Set(CameraData.CreatePrimary(new Vector3(0f, 1.4f, 0f)));

        host.RunFrames(BenchmarkPassReport.WarmupFrames, 1.0 / 60.0);
        rhi.WaitIdle();
        profiler.Reset();

        BenchmarkPassReport.RunMeasuredFrames(host, renderer, rhi, tracePath, out var metrics);
        var summary = profiler.ComputeSummary(0);
        double cpuWorkMs = System.Math.Max(0.0, summary.AvgFrameMs - metrics.AvgFenceWaitMs);
        double frameMs = System.Math.Max(cpuWorkMs, metrics.AvgGpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;
        Console.WriteLine(
            $"{label,-34} | {pointLightCount + shadowedSpots,6} | {cpuWorkMs,5:F2} ms | {metrics.AvgGpuMs,5:F2} ms | {metrics.MaxGpuMs,5:F2} ms | {fps,5:F0} | {metrics.AllocatedBytes,8} B");
        if (printPasses)
        {
            BenchmarkPassReport.Print(renderer, metrics.LastFrameUploadBytes);
        }
    }

    public static void RunWindowed(int pointLightCount = 512)
    {
        const uint width = 1280;
        const uint height = 720;
        pointLightCount = System.Math.Clamp(pointLightCount, 16, RenderScene.MaxLocalLights - 4);
        string seedSanPath = Core.BenchmarkAssetResolver.TryFindRepoAsset("Seed-san.vrm") ?? string.Empty;

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = $"Aibou Clustered Forward+ — {pointLightCount} Dynamic Point Lights + 4 Shadowed Spotlights | Drag Orbit, Wheel Zoom, ESC Exit";
                o.Width = width;
                o.Height = height;
                o.Resizable = false;
            })
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new DemoAssetProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.EnableClusteredLighting = true;
                o.MaxShadowedSpotLights = 4;
                o.LocalShadowAtlasSize = 2048;
                o.EnableTemporalJitter = false;
                o.UseGlobalIllumination(false)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddWorld(maxEntities: 2048)
            .AddWorldRendering()
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        renderer.Scene.Tonemap = TonemapMode.Aces;
        renderer.Scene.Exposure = 1.15f;
        renderer.Scene.BloomThreshold = 0.85f;
        renderer.Scene.BloomIntensity = 0.35f;

        // Build procedural gallery floor + pillars
        var floorMesh = CreateBoxMesh("GalleryFloor", 34f, 0.4f, 34f);
        var pillarMesh = CreateBoxMesh("GalleryPillar", 0.7f, 4.5f, 0.7f);
        var orbMesh = CreateSphereMesh("LightOrb", 0.12f, 8, 12);

        var floorMat = new AibouMaterial { Name = "DarkSlate", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        floorMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.18f, 0.20f, 0.24f, 1f));
        floorMat.SetScalar(MaterialParameterNames.Metallic, 0.25f);
        floorMat.SetScalar(MaterialParameterNames.Roughness, 0.38f);

        var pillarMat = new AibouMaterial { Name = "BrushedSteel", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        pillarMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.55f, 0.58f, 0.65f, 1f));
        pillarMat.SetScalar(MaterialParameterNames.Metallic, 0.75f);
        pillarMat.SetScalar(MaterialParameterNames.Roughness, 0.28f);

        var floorMeshH = content.RegisterMesh(floorMesh);
        var pillarMeshH = content.RegisterMesh(pillarMesh);
        var orbMeshH = content.RegisterMesh(orbMesh);
        var floorMatH = content.RegisterMaterial(floorMat);
        var pillarMatH = content.RegisterMaterial(pillarMat);

        var floorWorld = Matrix4x4.CreateTranslation(0f, -0.2f, 0f);
        renderer.Scene.AddInstance(floorMeshH, floorMatH, in floorWorld);

        // Ring of 16 pillars to cast dramatic spotlight shadows
        for (int i = 0; i < 16; i++)
        {
            float a = i * (MathF.PI * 2f / 16f);
            float r = (i % 2 == 0) ? 5.5f : 10.5f;
            var m = Matrix4x4.CreateTranslation(MathF.Cos(a) * r, 2.25f, MathF.Sin(a) * r);
            renderer.Scene.AddInstance(pillarMeshH, pillarMatH, in m);
        }

        // Center hero character (Seed-san if present)
        if (File.Exists(seedSanPath))
        {
            var vrm = content.LoadModelAsync(seedSanPath).GetAwaiter().GetResult();
            var hero = world.Spawn("Hero");
            hero.Position = Vector3.Zero;
            hero.Scale = new Vector3(1.35f);
            hero.Set(RenderModelData.Create(vrm));
        }

        // Precompute vibrant neon light orbits + emissive orb markers for first 128 lights
        var rng = new Random(42);
        var lightOrbits = new (float Radius, float Angle, float Speed, float Height, float BobPhase, Vector3 Color, float Range)[pointLightCount];
        var orbInstances = new uint[System.Math.Min(128, pointLightCount)];
        for (int i = 0; i < pointLightCount; i++)
        {
            float hue = (float)i / pointLightCount;
            Vector3 col = HsvToRgb(hue, 0.85f, 1.0f);
            float radius = 1.8f + (float)Math.Pow(rng.NextDouble(), 0.7) * 14.0f;
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float speed = (rng.Next(2) == 0 ? 1f : -1f) * (0.25f + (float)rng.NextDouble() * 0.65f) / MathF.Max(radius * 0.35f, 0.8f);
            float orbHeight = 0.45f + (float)rng.NextDouble() * 3.8f;
            float range = 3.2f + (float)rng.NextDouble() * 2.8f;
            lightOrbits[i] = (radius, angle, speed, orbHeight, (float)(rng.NextDouble() * Math.PI * 2.0), col, range);

            if (i < orbInstances.Length)
            {
                var orbMat = new AibouMaterial { Name = $"Orb_{i}", ShadingModel = MaterialShadingModel.Unlit };
                orbMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(col * 3.5f, 1f));
                orbMat.SetVector(MaterialParameterNames.Emissive, new Vector4(col * 3.5f, 1f));
                var orbMatH = content.RegisterMaterial(orbMat);
                var ident = Matrix4x4.Identity;
                orbInstances[i] = renderer.Scene.AddInstance(orbMeshH, orbMatH, in ident);
            }
        }

        // Very dim moonlight so the 512 clustered lights + 4 shadowed spotlights own the scene
        var sun = world.Spawn("Moon");
        var moonLight = DirectionalLightData.CreateDefault();
        moonLight.Color = new Vector3(0.35f, 0.45f, 0.7f);
        moonLight.Intensity = 0.12f;
        sun.Set(moonLight);

        var target = new Vector3(0f, 1.4f, 0f);
        var cam = world.Spawn("MainCam");
        cam.Set(CameraData.CreatePrimary(target));

        float yaw = 0.4f, pitch = 0.38f, dist = 16.5f;
        float elapsed = 0f;
        bool userInteracted = false;

        Console.WriteLine($"Live Clustered Forward+ showcase running ({pointLightCount} dynamic point lights + 4 shadowed spotlights)...");
        host.RunWithWindow(dt =>
        {
            elapsed += (float)dt;
            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape))
            {
                platform.Window.Dispose();
            }

            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                yaw -= input.MouseDelta.X * 0.008f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, 0.08f, 1.35f);
            }
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                dist = System.Math.Clamp(dist - input.ScrollWheelDelta * 0.8f, 3.0f, 32.0f);
            }
            if (!userInteracted)
            {
                yaw += (float)dt * 0.18f;
            }

            cam.Position = new Vector3(
                target.X + MathF.Sin(yaw) * MathF.Cos(pitch) * dist,
                target.Y + MathF.Sin(pitch) * dist,
                target.Z + MathF.Cos(yaw) * MathF.Cos(pitch) * dist);

            // Update 512 swirling clustered point lights
            var scene = renderer.Scene;
            scene.PointLightCount = pointLightCount;
            for (int i = 0; i < pointLightCount; i++)
            {
                var o = lightOrbits[i];
                float a = o.Angle + elapsed * o.Speed;
                float y = o.Height + MathF.Sin(elapsed * 2.2f + o.BobPhase) * 0.35f;
                var pos = new Vector3(MathF.Cos(a) * o.Radius, y, MathF.Sin(a) * o.Radius);
                scene.PointLights[i] = new PointLight
                {
                    Position = pos,
                    Color = o.Color,
                    Intensity = 6.5f,
                    Range = o.Range
                };

                if (i < orbInstances.Length)
                {
                    var m = Matrix4x4.CreateTranslation(pos);
                    scene.UpdateTransform(orbInstances[i], in m);
                }
            }

            // Update 4 sweeping shadowed spotlights aimed across the pillar ring
            scene.SpotLightCount = 4;
            Vector3[] spotColors =
            [
                new(1.0f, 0.92f, 0.78f),
                new(0.45f, 0.85f, 1.0f),
                new(1.0f, 0.45f, 0.75f),
                new(0.55f, 1.0f, 0.65f)
            ];
            for (int s = 0; s < 4; s++)
            {
                float sa = elapsed * 0.45f + s * (MathF.PI * 0.5f);
                var sp = new Vector3(MathF.Cos(sa) * 13.0f, 6.5f, MathF.Sin(sa) * 13.0f);
                var aim = new Vector3(MathF.Cos(sa + MathF.PI) * 2.0f, 0.8f, MathF.Sin(sa + MathF.PI) * 2.0f);
                var spot = SpotLight.Create(sp, aim - sp, 28.0f, 0.24f, 0.48f, spotColors[s], 42.0f);
                spot.CastShadows = true;
                scene.SpotLights[s] = spot;
            }
        });
    }

    private static Vector3 HsvToRgb(float h, float s, float v)
    {
        float c = v * s;
        float x = c * (1f - MathF.Abs((h * 6f) % 2f - 1f));
        float m = v - c;
        Vector3 rgb = (h * 6f) switch
        {
            < 1f => new(c, x, 0f),
            < 2f => new(x, c, 0f),
            < 3f => new(0f, c, x),
            < 4f => new(0f, x, c),
            < 5f => new(x, 0f, c),
            _ => new(c, 0f, x)
        };
        return rgb + new Vector3(m);
    }

    internal static AibouMesh CreateBoxMesh(string name, float sx, float sy, float sz)
    {
        float hx = sx * 0.5f, hy = sy * 0.5f, hz = sz * 0.5f;
        var verts = new List<AibouVertex>(24);
        var idx = new List<uint>(36);
        void Face(Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            uint baseV = (uint)verts.Count;
            verts.Add(new AibouVertex { Position = a, Normal = n, TexCoord = new(0, 0), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
            verts.Add(new AibouVertex { Position = b, Normal = n, TexCoord = new(1, 0), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
            verts.Add(new AibouVertex { Position = c, Normal = n, TexCoord = new(1, 1), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
            verts.Add(new AibouVertex { Position = d, Normal = n, TexCoord = new(0, 1), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
            idx.AddRange([baseV, baseV + 1, baseV + 2, baseV, baseV + 2, baseV + 3]);
        }
        Face(Vector3.UnitY, new(-hx, hy, hz), new(hx, hy, hz), new(hx, hy, -hz), new(-hx, hy, -hz));
        Face(-Vector3.UnitY, new(-hx, -hy, -hz), new(hx, -hy, -hz), new(hx, -hy, hz), new(-hx, -hy, hz));
        Face(Vector3.UnitZ, new(-hx, -hy, hz), new(hx, -hy, hz), new(hx, hy, hz), new(-hx, hy, hz));
        Face(-Vector3.UnitZ, new(hx, -hy, -hz), new(-hx, -hy, -hz), new(-hx, hy, -hz), new(hx, hy, -hz));
        Face(Vector3.UnitX, new(hx, -hy, hz), new(hx, -hy, -hz), new(hx, hy, -hz), new(hx, hy, hz));
        Face(-Vector3.UnitX, new(-hx, -hy, -hz), new(-hx, -hy, hz), new(-hx, hy, hz), new(-hx, hy, -hz));
        return GeometryPreprocessor.BuildLodsAndMeshlets(name, [.. verts], [.. idx]);
    }

    internal static AibouMesh CreateSphereMesh(string name, float r, int rings, int slices)
    {
        var verts = new List<AibouVertex>();
        var idx = new List<uint>();
        for (int y = 0; y <= rings; y++)
        {
            float v = (float)y / rings;
            float phi = v * MathF.PI;
            for (int x = 0; x <= slices; x++)
            {
                float u = (float)x / slices;
                float theta = u * MathF.PI * 2f;
                var n = new Vector3(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                verts.Add(new AibouVertex { Position = n * r, Normal = n, TexCoord = new(u, v), Tangent = new(1, 0, 0, 1), Color = Vector4.One });
            }
        }
        int stride = slices + 1;
        for (int y = 0; y < rings; y++)
        {
            for (int x = 0; x < slices; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = a + 1;
                uint c = (uint)((y + 1) * stride + x);
                uint d = c + 1;
                idx.AddRange([a, c, b, b, c, d]);
            }
        }
        return GeometryPreprocessor.BuildLodsAndMeshlets(name, [.. verts], [.. idx]);
    }

    private sealed class DemoAssetProvider : IContentProvider
    {
        public string Name => "ClusteredDemoSynthetic";
        public bool CanHandle(string uri) => false;
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            throw new FileNotFoundException(uri);
    }
}
