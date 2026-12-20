using BenchmarkDotNet.Attributes;
using ZLinq;

namespace Aibou.Benchmarks;

[MemoryDiagnoser]
public class GameplayQueryBenchmarks
{
    private readonly record struct Target(int Id, int DistanceSquared, int Health, bool Friendly);
    private const int RadiusSquared = 2500;
    private Target[] _targets = [];

    [Params(32, 1000, 10000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _targets = Enumerable.Range(1, Count)
            .Select(i => new Target(i, i * 997 % 10000, i * 47 % 101, i % 3 == 0)).ToArray();
        int expected = Loop();
        if (Linq() != expected || ZLinqStatic() != expected || LinqCapture() != expected || ZLinqCapture() != expected)
        {
            throw new InvalidOperationException("Target selection disagrees.");
        }
    }

    [Benchmark(Baseline = true)]
    public int Loop()
    {
        Target best = default;
        foreach (var t in _targets)
        {
            if (!t.Friendly && t.Health > 0 && t.DistanceSquared < RadiusSquared &&
                (best.Id == 0 || t.Health < best.Health))
            {
                best = t;
            }
        }

        return best.Id;
    }

    [Benchmark]
    public int Linq() => _targets
        .Where(static t => !t.Friendly && t.Health > 0 && t.DistanceSquared < RadiusSquared)
        .OrderBy(static t => t.Health).FirstOrDefault().Id;

    [Benchmark]
    public int ZLinqStatic() => _targets.AsValueEnumerable()
        .Where(static t => !t.Friendly && t.Health > 0 && t.DistanceSquared < RadiusSquared)
        .OrderBy(static t => t.Health).FirstOrDefault().Id;

    [Benchmark]
    public int LinqCapture()
    {
        int radius = RadiusSquared;
        return _targets.Where(t => !t.Friendly && t.Health > 0 && t.DistanceSquared < radius)
            .OrderBy(static t => t.Health).FirstOrDefault().Id;
    }

    [Benchmark]
    public int ZLinqCapture()
    {
        int radius = RadiusSquared;
        return _targets.AsValueEnumerable().Where(t => !t.Friendly && t.Health > 0 && t.DistanceSquared < radius)
            .OrderBy(static t => t.Health).FirstOrDefault().Id;
    }
}
