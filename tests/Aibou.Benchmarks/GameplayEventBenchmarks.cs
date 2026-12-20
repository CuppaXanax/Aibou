using BenchmarkDotNet.Attributes;
using R3;

namespace Aibou.Benchmarks;

[MemoryDiagnoser]
public class GameplayEventBenchmarks
{
    private readonly Subject<int> _damage = new();
    private Action<int>? _handlers;
    private int _total;

    [Params(1, 8, 64)]
    public int Subscribers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        for (int i = 0; i < Subscribers; i++)
        {
            _handlers += ApplyDamage;
            _damage.Subscribe(ApplyDamage);
        }

        if (Delegate() != Subscribers || Reactive() != Subscribers)
        {
            throw new InvalidOperationException("Damage fan-out disagrees.");
        }
    }

    private void ApplyDamage(int amount) => _total += amount;

    [Benchmark(Baseline = true)]
    public int Delegate()
    {
        _total = 0;
        _handlers!(1);
        return _total;
    }

    [Benchmark]
    public int Reactive()
    {
        _total = 0;
        _damage.OnNext(1);
        return _total;
    }

    [GlobalCleanup]
    public void Cleanup() => _damage.Dispose();
}
