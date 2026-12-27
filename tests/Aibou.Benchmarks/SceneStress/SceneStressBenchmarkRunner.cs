using System.Diagnostics;
using Aibou.Core.Deformation;
using Aibou.Animation;
using Aibou.Benchmarks.Core;
using Aibou.Core.Hosting;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;

namespace Aibou.Benchmarks;

internal static class SceneStressBenchmarkRunner
{
    private const uint Width = 1280, Height = 720;
    private static readonly string[] Scenes = StressScene.SceneNames;

    internal static void Run(string[] args)
    {
        bool window = args.Contains("--scene-window");
        int index = Array.IndexOf(args, window ? "--scene-window" : "--scene-suite") + 1;
        string? name = index < args.Length && !args[index].StartsWith("--", StringComparison.Ordinal) ? args[index] : null;
        if ((window && name is null) || (name is not null && !Scenes.Contains(name)))
        {
            throw new ArgumentException($"Choose one scene: {string.Join(", ", Scenes)}");
        }

        foreach (string scene in Scenes)
        {
            if (name is not null && name != scene)
            {
                continue;
            }

            RunScene(scene, window, args.Contains("--capture-rgba"), args.Contains("--passes"), name is not null || scene == Scenes[0]);
        }
    }

    private static void RunScene(string name, bool window, bool capture, bool passes, bool first)
    {
        using var scenario = new StressSceneBenchmarkScenario(name);
        var builder = AibouHostBuilder.Create();
        if (window)
        {
            builder.UseWindowsPlatform(o =>
            {
                o.Title = $"Aibou | {name} | D3D12";
                o.Width = Width;
                o.Height = Height;
                o.Resizable = false;
            });
        }

        builder.UseD3D12RHI(o =>
        {
            o.InitialWidth = Width;
            o.InitialHeight = Height;
        });
        scenario.ConfigureHost(builder, Width, Height);
        using var host = builder.Build();
        host.Start();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();
        if (rhi.Capabilities.IsSoftwareAdapter)
        {
            throw new InvalidOperationException("The scene suite requires a hardware D3D12 adapter.");
        }

        if (!window && first)
        {
            Console.WriteLine($"Aibou scene stress | {rhi.Capabilities.AdapterName} | D3D12 {Width}x{Height}, uncapped offscreen");
            Console.WriteLine($"{"Scene",-10} {"FPS",8} {"CPU ms",8} {"GPU avg",8} {"GPU p99",8} {"Draws",7} {"Alloc/60f",11} {"Scene tris",12} {"Local",7}");
        }
        scenario.Initialize(host.Services);
        var scene = scenario.ActiveScene!;
        if (window)
        {
            host.RunWithWindow(scene.Update);
            return;
        }

        const double dt = 1.0 / 60;
        const int frames = BenchmarkPassReport.MeasuredFrames;
        void Tick()
        {
            scene.Update(dt);
            host.Tick(dt);
            scene.ValidateCharacterFraming();
            if (renderer.DrawsDroppedLastFrame != 0 || renderer.SkinnedDrawsDroppedLastFrame != 0 ||
                renderer.DrawCallsLastFrame == 0 || renderer.UniqueSkinnedPalettesLastFrame != scene.CharacterCount)
            {
                throw new InvalidOperationException($"{name}: incomplete frame, {renderer.DrawsDroppedLastFrame} dropped draws, " +
                    $"{renderer.SkinnedDrawsDroppedLastFrame} dropped skinned draws, " +
                    $"{renderer.UniqueSkinnedPalettesLastFrame}/{scene.CharacterCount} character palettes.");
            }
        }

        // A clip can hold the same pose for several samples. Check motion over
        // the warmup window, excluding the initial transition out of bind pose.
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        var animated = new HashSet<DeformationHandle>(scene.CharacterCount);
        for (int i = 0; i < BenchmarkPassReport.WarmupFrames; i++)
        {
            Tick();
            if (i == 0 || animated.Count == scene.CharacterCount)
            {
                continue;
            }

            foreach (ref readonly var instance in renderer.Scene.GetInstancesSpan())
            {
                var rig = instance.Deformation;
                if (instance.Active && rig.IsValid && !animated.Contains(rig) &&
                    animation.TryGetDeformation(rig, out var pose) &&
                    !pose.CurrentBoneMatrices.SequenceEqual(pose.PreviousBoneMatrices))
                {
                    animated.Add(rig);
                }
            }
        }
        if (animated.Count != scene.CharacterCount)
        {
            throw new InvalidOperationException($"{name}: only {animated.Count}/{scene.CharacterCount} poses changed during warmup.");
        }

        rhi.WaitIdle();
        double[] gpu = new double[frames];
        double fence = 0;
        int draws = 0;
        long before = GC.GetTotalAllocatedBytes(precise: true);
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++)
        {
            Tick();
            draws += renderer.DrawCallsLastFrame;
            fence += rhi.LastFrameFenceWaitMs;
            if (i >= rhi.FrameLatency)
            {
                gpu[i - rhi.FrameLatency] = rhi.LastGpuFrameTimeMs;
            }
        }
        double cpu = (Stopwatch.GetElapsedTime(start).TotalMilliseconds - fence) / frames;
        rhi.WaitIdle();
        double fps = frames / Stopwatch.GetElapsedTime(start).TotalSeconds;
        long allocation = GC.GetTotalAllocatedBytes(precise: true) - before;
        // Timestamp queries resolve on slot reuse. Drain outside the timed and allocation windows.
        for (int i = 0; i < rhi.FrameLatency; i++)
        {
            Tick();
            gpu[frames - rhi.FrameLatency + i] = rhi.LastGpuFrameTimeMs;
        }
        rhi.WaitIdle();
        Array.Sort(gpu);
        if (gpu[0] <= 0 || !double.IsFinite(gpu[^1]))
        {
            throw new InvalidOperationException("GPU timestamps unavailable.");
        }

        Console.WriteLine($"{name,-10} {fps,8:F1} {cpu,8:F3} {gpu.Average(),8:F3} {gpu[(int)Math.Ceiling(frames * .99) - 1],8:F3} " +
            $"{(double)draws / frames,7:F1} {allocation,11} {scene.Triangles,12:N0} {renderer.Scene.PointLightCount + renderer.Scene.SpotLightCount,7}");
        Console.WriteLine($"  {scene.ObjectCount:N0} objects, {scene.MaterialCount} materials, {scene.VrmModelCount} VRMs, " +
            $"{renderer.UniqueSkinnedPalettesLastFrame}/{scene.CharacterCount} palettes, " +
            $"{renderer.DrawsDroppedLastFrame}/{renderer.SkinnedDrawsDroppedLastFrame} dropped draws/skinned draws; " +
            $"last frame: {renderer.DrawCallsLastFrame} draws ({renderer.ShadowDrawsLastFrame} shadow).");
        Console.WriteLine($"  GPU visibility: {renderer.GpuSceneHiZDispatchesLastFrame} Hi-Z dispatches, " +
            $"{renderer.GpuSceneIndirectDrawsLastFrame} indexed indirect draws.");
        if (passes)
        {
            BenchmarkPassReport.Print(renderer, rhi.LastFrameUploadBytes);
        }

        if (capture)
        {
            var pixels = new byte[Width * Height * 4];
            if (!rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out uint w, out uint h) || w != Width || h != Height)
            {
                throw new InvalidOperationException($"Failed to read {name} at {Width}x{Height}.");
            }

            File.WriteAllBytes($"aibou-{name}.rgba", pixels);
        }
    }
}
