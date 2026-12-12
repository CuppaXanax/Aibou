using BenchmarkDotNet.Running;

namespace Aibou.Benchmarks;

public static class Program
{
    public static async Task Main(string[] args)
    {
        if (args.Contains("--gpu"))
        {
            await GpuStressRunner.RunAllAsync();
            return;
        }
        if (args.Contains("--scale"))
        {
            EcsScaleRunner.Run();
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
            VirtualGeometryBenchmarkRunner.RunAll();
            return;
        }
        if (args.Contains("--visbuffer-window"))
        {
            VirtualGeometryWindowRunner.RunWindowed();
            return;
        }
        if (args.Contains("--shader-window"))
        {
            ShaderShowcaseWindowRunner.RunWindowed();
            return;
        }
        if (args.Contains("--anime-crowd"))
        {
            await AnimeCrowdBenchmarkRunner.RunAsync();
            return;
        }
        if (args.Contains("--eve-fleet-window"))
        {
            EveFleetBenchmarkRunner.RunWindowed();
            return;
        }
        if (args.Contains("--eve-fleet"))
        {
            await EveFleetBenchmarkRunner.RunAsync();
            return;
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
