using BenchmarkDotNet.Attributes;
using ZLinq;

namespace Aibou.Benchmarks;

[MemoryDiagnoser]
public class UploadQueryBenchmarks
{
    private (int Bytes, bool Resident)[] _meshes = [];

    [Params(32, 1024, 16384)]
    public int Count { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _meshes = new (int, bool)[Count];
        for (int i = 0; i < Count; i++)
        {
            _meshes[i] = (256 + i % 4096, i % 4 == 0);
        }

        if (SpanLoop() != Linq() || SpanLoop() != ValueQuery())
        {
            throw new InvalidOperationException("Upload query results disagree.");
        }
    }

    [Benchmark(Baseline = true)]
    public long SpanLoop()
    {
        long bytes = 0;
        foreach (ref readonly var mesh in _meshes.AsSpan())
        {
            if (!mesh.Resident)
            {
                bytes += mesh.Bytes;
            }
        }

        return bytes;
    }

    [Benchmark]
    public long Linq() => _meshes.Where(static m => !m.Resident).Sum(static m => (long)m.Bytes);

    [Benchmark]
    public long ValueQuery() => _meshes.AsValueEnumerable().Where(static m => !m.Resident).Sum(static m => (long)m.Bytes);
}
