using Aibou.Core.Jobs;
using BenchmarkDotNet.Attributes;

namespace Aibou.Benchmarks;

[MemoryDiagnoser]
public sealed class JobGraphBenchmarks
{
    private static readonly JobRangeDelegate s_range = static (_, _, _) => { };
    private JobScheduler _scheduler = null!;
    private JobGraph _graph = null!;

    [GlobalSetup]
    public void Setup()
    {
        _scheduler = new JobScheduler();
        var builder = new JobGraphBuilder();
        JobNodeHandle poll = builder.Add(static () => { });
        JobNodeHandle simulate = builder.Add(static () => { }, poll);
        JobNodeHandle animate = builder.Add(static () => { }, poll);
        builder.Add(static () => { }, simulate, animate);
        _graph = builder.Compile();

        for (int i = 0; i < 16; i++)
        {
            _scheduler.Complete(_scheduler.Execute(_graph));
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _scheduler.Dispose();

    [Benchmark(Baseline = true)]
    public JobHandle DispatchParallelFor() =>
        _scheduler.DispatchParallelFor(64, 1, s_range, adaptiveInlineThreshold: 0);

    [Benchmark]
    public void ReusableCompiledGraph() =>
        _scheduler.Complete(_scheduler.Execute(_graph));
}
