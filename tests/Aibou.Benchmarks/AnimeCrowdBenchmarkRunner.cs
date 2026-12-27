using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Benchmarks;

/// <summary>
/// Full-stack Anime / NPR Crowd stress benchmark exercising real animated <c>Seed-san.vrm</c> characters
/// through the complete 10/10 Anime/Trigun pipeline:
/// 4-cascade CSM + Preetham Sky/IBL + GTAO + DDGI Probe GI + DepthPrePass + HairShadowPass +
/// MainGeometryPass + OutlinePass + EdgeOutlinePass + Karis Bloom + Display-Space FXAA.
/// </summary>
public static class AnimeCrowdBenchmarkRunner
{
    public static async Task RunAsync(string? tracePath = null)
    {
        Console.WriteLine("=== Aibou Full-Stack Anime/NPR Crowd Stress Benchmark (Direct3D 12) ===");
        Console.WriteLine("Stack: 4x CSM + Sky/IBL + 16 LocalLights + GTAO + ProbeGI (RsmUpdateInterval=4) + DepthPrePass + HairShadow + Morphs + Outlines + EdgeLines + Bloom + FXAA");
        Console.WriteLine($"{"Scenario",-28} | {"Chars",5} | {"Draws",6} | {"CPU work",8} | {"GPU avg",8} | {"GPU p99",8} | {"FPS",5} | {"MaxDrop",9} | {"Alloc/60f",10}");
        Console.WriteLine(new string('-', 112));

        await RunScenarioAsync("1x   Seed-san | 1080p", 1, 1920, 1080);
        await RunScenarioAsync("10x  Seed-san | 1080p", 10, 1920, 1080);
        await RunScenarioAsync("25x  Seed-san | 1080p", 25, 1920, 1080, tracePath);
        await RunScenarioAsync("50x  Seed-san | 1080p", 50, 1920, 1080);
        await RunScenarioAsync("100x Seed-san | 1080p", 100, 1920, 1080);
        await RunScenarioAsync("250x Seed-san | 1080p", 250, 1920, 1080);
        await RunScenarioAsync("500x Seed-san | 1080p", 500, 1920, 1080);
        await RunScenarioAsync("1000x Seed-san | 1080p", 1000, 1920, 1080);
        await RunScenarioAsync("1x   Seed-san | 4K", 1, 3840, 2160);
        await RunScenarioAsync("10x  Seed-san | 4K", 10, 3840, 2160);
    }

    public static void RunWindowed(int characterCount = 10)
    {
        const uint width = 1280;
        const uint height = 720;
        string seedSanPath = Core.BenchmarkAssetResolver.TryFindRepoAsset("Seed-san.vrm") ?? string.Empty;
        int maxInstances = System.Math.Max(8192, characterCount * 32);
        int maxDraws = System.Math.Max(16384, characterCount * 160);

        using var host = AibouHostBuilder.Create()
            .UseWindowsPlatform(o =>
            {
                o.Title = $"Aibou Anime Crowd — {characterCount}x Seed-san Full 10/10 NPR Stack | Drag Orbit, Wheel Zoom, ESC Exit";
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
            .AddContentProvider(_ => new SyntheticVrmProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.MaxSceneInstances = maxInstances;
                o.MaxDrawsPerFrame = maxDraws;
                ConfigureSkinning(o, characterCount);
                o.RsmUpdateInterval = 4;
                o.OutlineMaxDistance = 18f;
                o.HairShadowMaxDistance = 18f;
                o.TransparentMinScreenRadiusPx = 6f;
                o.SmallFeatureMinScreenRadiusPx = 3.5f;
                o.EnableTemporalJitter = false;
                o.UseGlobalIllumination(true)
                 .UseStylizedNpr(screenSpaceOutlines: true)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddWorld(maxEntities: System.Math.Max(4096, characterCount * 8))
            .AddWorldRendering()
            .AddRuntime()
            .Build();

        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        renderer.Scene.Tonemap = TonemapMode.NprGraphic;
        renderer.Scene.BloomIntensity = 0.2f;
        renderer.Scene.ScreenSpaceOutlineStrength = 0.65f;

        var vrmHandle = File.Exists(seedSanPath)
            ? content.LoadModelAsync(seedSanPath).GetAwaiter().GetResult()
            : content.LoadModelAsync("crowd://avatar.vrm").GetAwaiter().GetResult();

        // Respect each VRM material's authored outlineWidth; never force thick hulls onto face/mouth/eye materials.
        if (content.TryGetModel(vrmHandle, out var model) && model is not null)
        {
            ConfigureAnimeMaterials(content, renderer, model);
        }
        var syntheticClips = model is { Animations.Length: 0 }
            ? RegisterSyntheticIdleClips(host.Services.GetRequiredService<ContentManager>(), model)
            : [];
        var random = new Random(0xA1B0);
        var animation = host.Services.GetRequiredService<IAnimationSystem>();

        int cols = (int)MathF.Ceiling(MathF.Sqrt(characterCount));
        int rows = (characterCount + cols - 1) / Math.Max(cols, 1);
        world.AddSystem(new CrowdMorphSystem(host.Services.GetRequiredService<IAnimationSystem>()));
        PopulateCrowdPointLights(renderer.Scene, cols, rows);
        for (int i = 0; i < characterCount; i++)
        {
            int row = i / cols;
            int col = i % cols;
            var avatar = world.Spawn($"Anime_{i}");
            avatar.Position = new Vector3((col - (cols - 1) * 0.5f) * 1.4f, 0f, -(row - (rows - 1) * 0.5f) * 1.6f);
            world.BindModelAnimation(avatar, vrmHandle);
            if (syntheticClips.Length > 0 && avatar.Has<AnimatorData>())
            {
                animation.PlayClip(
                    avatar.GetRef<AnimatorData>().Handle,
                    syntheticClips[random.Next(syntheticClips.Length)]);
            }

            avatar.Set(RenderModelData.Create(vrmHandle));
        }

        var target = new Vector3(0f, 0.9f, 0f);
        var cam = world.Spawn("MainCam");
        cam.Set(CameraData.CreatePrimary(target));
        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        float yaw = 0.0f, pitch = 0.16f, dist = 3.2f + cols * 0.9f;
        bool userInteracted = false;

        Console.WriteLine($"Live Anime Crowd window running ({characterCount}x Seed-san full 10/10 NPR stack)...");
        host.RunWithWindow(dt =>
        {
            var input = platform.Input;
            if (input.WasKeyPressed(KeyCode.Escape))
            {
                platform.Window.Dispose();
            }

            if (input.IsMouseButtonDown(MouseButton.Left))
            {
                userInteracted = true;
                yaw -= input.MouseDelta.X * 0.008f;
                pitch = System.Math.Clamp(pitch + input.MouseDelta.Y * 0.006f, -1.2f, 1.2f);
            }
            if (MathF.Abs(input.ScrollWheelDelta) > 0.001f)
            {
                dist = System.Math.Clamp(dist - input.ScrollWheelDelta * 0.45f, 1.2f, 35.0f);
            }
            if (!userInteracted)
            {
                yaw += (float)dt * 0.25f;
            }

            cam.Position = new Vector3(
                target.X + MathF.Sin(yaw) * MathF.Cos(pitch) * dist,
                target.Y + MathF.Sin(pitch) * dist,
                target.Z + MathF.Cos(yaw) * MathF.Cos(pitch) * dist);
        });
    }

    private static async Task RunScenarioAsync(string label, int characterCount, uint width, uint height, string? tracePath = null)
    {
        string seedSanPath = Core.BenchmarkAssetResolver.TryFindRepoAsset("Seed-san.vrm") ?? string.Empty;
        var profiler = new FrameProfiler();

        // Scale draw & scene capacities so we measure real throughput before hitting default soft caps.
        int maxInstances = System.Math.Max(8192, characterCount * 32);
        int maxDraws = System.Math.Max(8192, characterCount * 160);

        using var host = AibouHostBuilder.Create()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddContentSystem(o => { o.ContentRoot = Path.GetDirectoryName(seedSanPath) ?? AppContext.BaseDirectory; })
            .AddContentProvider(_ => new SyntheticVrmProvider())
            .AddAnimationSystem()
            .AddStandard3DRenderer(o =>
            {
                o.Width = width;
                o.Height = height;
                o.MaxSceneInstances = maxInstances;
                o.MaxDrawsPerFrame = maxDraws;
                ConfigureSkinning(o, characterCount);
                o.RsmUpdateInterval = 4;
                o.OutlineMaxDistance = 18f;
                o.HairShadowMaxDistance = 18f;
                o.SmallFeatureMinScreenRadiusPx = 3.5f;
                o.TransparentMinScreenRadiusPx = 6f;
                o.UseGlobalIllumination(true)
                 .UseStylizedNpr(screenSpaceOutlines: true)
                 .UsePostProcessing(bloom: true, fxaa: true);
            })
            .AddWorld(maxEntities: System.Math.Max(4096, characterCount * 8))
            .AddWorldRendering()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        renderer.Scene.Tonemap = TonemapMode.NprGraphic;
        renderer.Scene.BloomIntensity = 0.2f;
        renderer.Scene.ScreenSpaceOutlineStrength = 0.65f;

        var vrmHandle = File.Exists(seedSanPath)
            ? await content.LoadModelAsync(seedSanPath)
            : await content.LoadModelAsync("crowd://avatar.vrm");

        content.TryGetModel(vrmHandle, out var model);
        int primsPerChar = model?.Meshes.Length ?? 1;

        // Respect each VRM material's authored outlineWidth; keep face/mouth/eye meshes free of thick inverted hulls.
        if (model is not null)
        {
            ConfigureAnimeMaterials(content, renderer, model);
        }
        var syntheticClips = model is { Animations.Length: 0 }
            ? RegisterSyntheticIdleClips(host.Services.GetRequiredService<ContentManager>(), model)
            : [];
        var random = new Random(0xA1B0);
        var animation = host.Services.GetRequiredService<IAnimationSystem>();

        // Arrange crowd in a compact grid facing the camera
        int cols = (int)MathF.Ceiling(MathF.Sqrt(characterCount));
        int rows = (characterCount + cols - 1) / Math.Max(cols, 1);
        world.AddSystem(new CrowdMorphSystem(host.Services.GetRequiredService<IAnimationSystem>()));
        PopulateCrowdPointLights(renderer.Scene, cols, rows);
        for (int i = 0; i < characterCount; i++)
        {
            int row = i / cols;
            int col = i % cols;
            var avatar = world.Spawn($"Anime_{i}");
            avatar.Position = new Vector3((col - (cols - 1) * 0.5f) * 1.4f, 0f, -row * 1.6f);
            world.BindModelAnimation(avatar, vrmHandle);
            if (syntheticClips.Length > 0 && avatar.Has<AnimatorData>())
            {
                animation.PlayClip(
                    avatar.GetRef<AnimatorData>().Handle,
                    syntheticClips[random.Next(syntheticClips.Length)]);
            }

            avatar.Set(RenderModelData.Create(vrmHandle));
        }

        float camDist = 3.2f + cols * 0.9f;
        var cam = world.Spawn("MainCam");
        cam.Position = new Vector3(0f, 1.5f + cols * 0.15f, camDist);
        cam.Set(CameraData.CreatePrimary(new Vector3(0f, 0.9f, -(characterCount / Math.Max(cols, 1)) * 0.6f)));

        var sun = world.Spawn("Sun");
        sun.Set(DirectionalLightData.CreateDefault());

        // Warmup past .NET Tiered-PGO's 30-call threshold so pipelines, textures, mips, and JIT settle
        host.RunFrames(BenchmarkPassReport.WarmupFrames, 1.0 / 60.0);
        rhi.WaitIdle();
        profiler.Reset();

        PerfettoTraceRecorder? trace = BenchmarkPassReport.RunMeasuredFrames(host, renderer, rhi, tracePath, out var metrics);

        var s = profiler.ComputeSummary(0);
        double cpuWorkMs = System.Math.Max(0.0, s.AvgFrameMs - metrics.AvgFenceWaitMs);
        double frameMs = System.Math.Max(s.AvgFrameMs, metrics.AvgGpuMs);
        double fps = frameMs > 0.0001 ? 1000.0 / frameMs : 0;
        string dropped = $"{metrics.MaxDrawsDropped}/{metrics.MaxSkinnedDrawsDropped}";

        Console.WriteLine(
            $"{label,-28} | {characterCount,5} | {renderer.DrawCallsLastFrame,6} | {cpuWorkMs,5:F2} ms | {metrics.AvgGpuMs,5:F2} ms | {metrics.P99GpuMs,5:F2} ms | {fps,5:F0} | {dropped,9} | {metrics.AllocatedBytes,8} B");
        if (characterCount == 25 || characterCount == 100 || characterCount == 1000)
        {
            BenchmarkPassReport.Print(renderer, metrics.LastFrameUploadBytes);
        }

        if (trace is not null)
        {
            BenchmarkPassReport.CompleteTrace(host, rhi, trace, tracePath!);
        }
    }

    internal static void ConfigureAnimeMaterials(IContentManager content, RendererSubsystem renderer, AibouModel model)
    {
        for (int m = 0; m < model.Materials.Length; m++)
        {
            if (!content.TryGetMaterial(model.Materials[m], out var mat) || mat is null)
            {
                continue;
            }

            bool isFaceOrEye = mat.Name.Contains("eye", StringComparison.OrdinalIgnoreCase)
                || mat.Name.Contains("face", StringComparison.OrdinalIgnoreCase)
                || mat.Name.Contains("body_bake", StringComparison.OrdinalIgnoreCase);
            if (isFaceOrEye)
            {
                mat.SetScalar(MaterialParameterNames.OutlineWidth, 0.0f);
            }
            else if (mat.GetScalar(MaterialParameterNames.OutlineWidth, 0.0f) <= 0.0001f)
            {
                mat.SetScalar(MaterialParameterNames.OutlineWidth, 0.0015f);
            }

            if (renderer.Materials is not null)
            {
                var matInst = renderer.Materials.Resolve(model.Materials[m], mat);
                if (mat.Name.Contains("hair", StringComparison.OrdinalIgnoreCase))
                {
                    matInst.CastsHairShadow = true;
                }
                if (mat.Name.Contains("head", StringComparison.OrdinalIgnoreCase)
                    || mat.Name.Contains("face", StringComparison.OrdinalIgnoreCase))
                {
                    matInst.ReceivesHairShadow = true;
                }
            }
        }
    }

    private static void PopulateCrowdPointLights(RenderScene scene, int cols, int rows)
    {
        float radiusX = System.Math.Max(2.5f, cols * 0.85f);
        float radiusZ = System.Math.Max(2.5f, rows * 0.95f);
        float centerZ = -(rows - 1) * 0.8f;

        const int crowdLightCount = 16;
        scene.PointLightCount = crowdLightCount;
        for (int i = 0; i < crowdLightCount; i++)
        {
            float angle = i * (MathF.PI * 2.0f / crowdLightCount);
            float x = MathF.Cos(angle) * radiusX;
            float z = centerZ + MathF.Sin(angle) * radiusZ;
            float y = 1.3f + (i % 3) * 0.65f;
            Vector3 color = (i % 4) switch
            {
                0 => new Vector3(1.0f, 0.65f, 0.35f),
                1 => new Vector3(0.45f, 0.78f, 1.0f),
                2 => new Vector3(1.0f, 0.48f, 0.78f),
                _ => new Vector3(0.65f, 1.0f, 0.75f)
            };
            scene.PointLights[i] = PointLight.Create(new Vector3(x, y, z), 7.5f, color, 1.6f);
        }
    }

    private static void ConfigureSkinning(RendererOptions options, int characterCount)
    {
        options.MaxSkinnedPalettesPerFrame = System.Math.Max(1024, characterCount + 64);
        // Seed-san has 147 nodes; the bone arena aligns each palette to four matrices.
        options.MaxBoneMatricesPerFrame = System.Math.Max(1024 * 128, characterCount * 148);
    }

    private static AssetHandle<AibouAnimationClip>[] RegisterSyntheticIdleClips(ContentManager content, AibouModel model)
    {
        if (!content.TryGetSkeleton(model.Skeleton, out var skeleton) || skeleton is null)
        {
            return [];
        }

        const int phaseCount = 16;
        const float duration = 2f;
        float[] times = [0f, 0.5f, 1f, 1.5f, 2f];
        var joints = new List<(int Index, float Amplitude, Vector3 Axis)>();
        for (int i = 0; i < skeleton.Joints.Length; i++)
        {
            string jointName = skeleton.Joints[i].HumanoidBoneName ?? skeleton.Joints[i].Name;
            if (jointName.Contains("spine", StringComparison.OrdinalIgnoreCase)
                || jointName.Contains("chest", StringComparison.OrdinalIgnoreCase))
            {
                joints.Add((i, 0.035f, Vector3.UnitZ));
            }
            else if (jointName.Contains("head", StringComparison.OrdinalIgnoreCase)
                || jointName.Contains("neck", StringComparison.OrdinalIgnoreCase))
            {
                joints.Add((i, 0.025f, Vector3.UnitY));
            }
            else if (jointName.Contains("arm", StringComparison.OrdinalIgnoreCase))
            {
                float sign = jointName.Contains("left", StringComparison.OrdinalIgnoreCase) ? 1f : -1f;
                joints.Add((i, 0.04f, new Vector3(0f, 0f, sign)));
            }
        }

        if (joints.Count == 0)
        {
            return [];
        }

        var handles = new AssetHandle<AibouAnimationClip>[phaseCount];
        for (int phaseIndex = 0; phaseIndex < phaseCount; phaseIndex++)
        {
            float phase = phaseIndex * (MathF.Tau / phaseCount);
            var channels = new JointAnimationChannel[joints.Count];
            for (int jointIndex = 0; jointIndex < joints.Count; jointIndex++)
            {
                var (index, amplitude, axis) = joints[jointIndex];
                var rotations = new Quaternion[times.Length];
                for (int key = 0; key < times.Length; key++)
                {
                    float angle = MathF.Sin(phase + times[key] * MathF.Tau / duration) * amplitude;
                    rotations[key] = Quaternion.CreateFromAxisAngle(axis, angle);
                }

                channels[jointIndex] = new JointAnimationChannel
                {
                    JointIndex = index,
                    Times = times,
                    Rotations = rotations
                };
            }

            handles[phaseIndex] = content.RegisterAnimationClip(new AibouAnimationClip
            {
                Name = $"AnimeCrowdIdle_{phaseIndex}",
                DurationSeconds = duration,
                JointChannels = channels
            });
        }

        return handles;
    }

    private sealed class CrowdMorphSystem(IAnimationSystem animation) : IWorldSystem
    {
        private float _time;
        public TickPhase Phase => TickPhase.PrePhysics;

        public void Execute(EntityWorld world, float deltaTime)
        {
            _time += deltaTime;
            var animTable = world.Table<AnimatorData>();
            var values = animTable.Values;
            for (int i = 0; i < values.Length; i++)
            {
                DeformationHandle handle = values[i].Handle;
                if (!handle.IsValid)
                {
                    continue;
                }

                float phase = _time * 3.0f + i * 0.37f;
                float blink = 0.5f + 0.5f * MathF.Sin(phase);
                animation.SetMorphWeightOverride(handle, 0, blink);
            }
        }
    }

    internal sealed class SyntheticVrmProvider : IContentProvider
    {
        public string Name => "AnimeCrowdSynthetic";
        public bool CanHandle(string uri) => uri.StartsWith("crowd://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            byte[] data = SampleAssetGenerator.GenerateVrm1HumanoidAvatar();
            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }
}
