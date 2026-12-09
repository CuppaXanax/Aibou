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

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
