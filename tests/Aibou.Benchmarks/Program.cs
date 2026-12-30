using BenchmarkDotNet.Running;

namespace Aibou.Benchmarks;

public static class Program
{
    public static async Task Main(string[] args)
    {
        if (args.Contains("--aegis-arena"))
        {
            Core.AegisArenaBenchmark.Run(args.Contains("--quick"), Console.Out);
            return;
        }
        if (args is ["--gameplay-gc", ..])
        {
            Environment.ExitCode = GameplayGc.GameplayRunner.Run(args[1..], static o => new GameplayRaidScene(o.Actors, o.Hz));
            return;
        }

        int traceIndex = Array.IndexOf(args, "--trace");
        if (traceIndex >= 0 && (traceIndex + 1 >= args.Length || string.IsNullOrWhiteSpace(args[traceIndex + 1])))
        {
            throw new ArgumentException("--trace requires an output .json path.");
        }

        string? tracePath = traceIndex >= 0 ? args[traceIndex + 1] : null;
        if (tracePath is not null && !args.Contains("--anime-crowd") && !args.Contains("--eve-fleet"))
        {
            throw new ArgumentException("--trace is supported with --anime-crowd and --eve-fleet.");
        }

        if (args.Contains("--scene-suite") || args.Contains("--scene-window"))
        {
            SceneStressBenchmarkRunner.Run(args);
            return;
        }
        if (args.Contains("--vfx"))
        {
            VFXBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--drawing"))
        {
            DrawingBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--typography"))
        {
            TypographyBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--math"))
        {
            MathBenchmarkRunner.Run();
            return;
        }
        int shard = Array.FindIndex(args, arg => arg is "--mmo-shard" or "--mmo-shard-window");
        bool island = args.Contains("--br-50k") || args.Contains("--br-50k-window");
        if (island || shard >= 0 || args.Contains("--mmo-arena") || args.Contains("--mmo-arena-window"))
        {
            bool windowed = args.Contains("--mmo-arena-window") || args.Contains("--mmo-shard-window") || args.Contains("--br-50k-window");
            if (island && (shard >= 0 || args.Contains("--mmo-arena") || args.Contains("--mmo-arena-window")))
            {
                throw new ArgumentException("Select only one MMO benchmark preset.");
            }
            int count = 1000;
            if (shard >= 0 && shard + 1 < args.Length && args[shard + 1] != "--capture" &&
                (!int.TryParse(args[shard + 1], out count) || count is < 1 or > 2048))
            {
                throw new ArgumentException("Shard player count must be between 1 and 2048.");
            }
            int capture = Array.IndexOf(args, "--capture");
            if (capture >= 0 && (capture + 1 == args.Length || windowed))
            {
                throw new ArgumentException("Use --capture <output.png> with a headless MMO benchmark.");
            }

            var layout = new MmoArenaLayout(shard >= 0 ? count : null, island, args.Contains("--60hz"));
            MmoArenaBenchmarkRunner.Run(windowed, capture >= 0 ? args[capture + 1] : null, layout);
            return;
        }
        if (args.FirstOrDefault() == "--udp-soak")
        {
            UdpSoakRunner.Run(args);
            return;
        }
        if (args.Contains("--netcode-prod"))
        {
            NetcodeProductionBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--netcode-arena"))
        {
            int seconds = 5;
            int idx = Array.IndexOf(args, "--netcode-arena");
            if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out int parsed) && parsed > 0)
            {
                seconds = parsed;
            }
            NetcodeProductionBenchmarkRunner.RunArenaSoak(seconds);
            return;
        }
        if (args.Contains("--netcode-scale"))
        {
            NetcodeScalingBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--netcode"))
        {
            NetcodeBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--gpu"))
        {
            await GpuStressRunner.RunAllAsync();
            return;
        }
        if (args.Contains("--world-phase"))
        {
            WorldPhaseBenchmark.Run();
            return;
        }
        if (args.Contains("--scale"))
        {
            EcsScaleRunner.Run();
            return;
        }
        if (args.Contains("--perf-floor"))
        {
            PerformanceFloorRunner.Run();
            return;
        }
        if (args.Contains("--perf-contracts"))
        {
            PerformanceContractRunner.Run(args);
            return;
        }
        if (args.Contains("--perf-epic12"))
        {
            await Epic12PerformanceRunner.RunAsync(args);
            return;
        }
        if (args.Contains("--gpu-driven"))
        {
            await GpuDrivenStressRunner.RunAllAsync();
            return;
        }
        if (args.Contains("--e2e-window"))
        {
            MixedE2EBenchmarkRunner.RunWindowed();
            return;
        }
        if (args.Contains("--e2e"))
        {
            await MixedE2EBenchmarkRunner.RunAsync();
            return;
        }
        if (args.Contains("--physics-window"))
        {
            PhysicsBenchmarkRunner.RunWindowed();
            return;
        }
        if (args.Contains("--physics"))
        {
            PhysicsBenchmarkRunner.Run();
            return;
        }
        if (args.Contains("--vg-bench"))
        {
            if (args.Contains("--ci"))
            {
                VirtualGeometryBenchmarkRunner.RunCiBudget();
            }
            else
            {
                VirtualGeometryBenchmarkRunner.RunAll();
            }

            return;
        }
        if (args.Contains("--visbuffer-window"))
        {
            int index = Array.IndexOf(args, "--error-px");
            float threshold = 0.75f;
            if (index >= 0 && (index + 1 >= args.Length ||
                !float.TryParse(args[index + 1], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out threshold)))
            {
                throw new ArgumentException("--error-px requires a positive number of pixels.");
            }

            VirtualGeometryWindowRunner.RunWindowed(threshold);
            return;
        }
        if (args.Contains("--shader-window"))
        {
            ShaderShowcaseWindowRunner.RunWindowed();
            return;
        }
        if (args.Contains("--anime-crowd-window"))
        {
            int count = 10;
            int idx = Array.IndexOf(args, "--anime-crowd-window");
            if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out int parsed) && parsed > 0)
            {
                count = parsed;
            }
            AnimeCrowdBenchmarkRunner.RunWindowed(count);
            return;
        }
        if (args.Contains("--anime-crowd"))
        {
            await AnimeCrowdBenchmarkRunner.RunAsync(tracePath);
            return;
        }
        if (args.Contains("--clustered-lights-window"))
        {
            int count = 512;
            int idx = Array.IndexOf(args, "--clustered-lights-window");
            if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out int parsed) && parsed > 0)
            {
                count = parsed;
            }
            ClusteredLightsDemoRunner.RunWindowed(count);
            return;
        }
        if (args.Contains("--clustered-lights"))
        {
            await ClusteredLightsDemoRunner.RunBenchmarkAsync(tracePath);
            return;
        }
        if (args.Contains("--eve-fleet-window"))
        {
            int ships = 25_000;
            int idx = Array.IndexOf(args, "--eve-fleet-window");
            if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out int parsed) && parsed > 0)
            {
                ships = parsed;
            }
            EveFleetBenchmarkRunner.RunWindowed(ships);
            return;
        }
        if (args.Contains("--eve-fleet"))
        {
            await EveFleetBenchmarkRunner.RunAsync(tracePath);
            return;
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
