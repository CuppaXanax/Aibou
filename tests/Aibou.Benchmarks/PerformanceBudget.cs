namespace Aibou.Benchmarks;

/// <summary>Stable, intentionally conservative budgets for the repeatable benchmark profiles.</summary>
internal sealed record PerformanceBudget
{
    public int ArenaIterations { get; init; } = 2_000;
    public int PoolIterations { get; init; } = 2_000;
    public int WorldIterations { get; init; } = 240;
    public long MaxMeasuredAllocations { get; init; } = 0;
    public double MaxArenaMs { get; init; } = 250;
    public double MaxPoolMs { get; init; } = 500;
    public double MaxWorldMs { get; init; } = 500;

    public static PerformanceBudget FromEnvironment()
    {
        return new PerformanceBudget
        {
            MaxArenaMs = ReadDouble("AIBOU_PERF_MAX_ARENA_MS", 250),
            MaxPoolMs = ReadDouble("AIBOU_PERF_MAX_POOL_MS", 500),
            MaxWorldMs = ReadDouble("AIBOU_PERF_MAX_WORLD_MS", 500),
            MaxMeasuredAllocations = ReadLong("AIBOU_PERF_MAX_ALLOCATIONS", 0)
        };
    }

    private static double ReadDouble(string name, double fallback) =>
        double.TryParse(Environment.GetEnvironmentVariable(name), out double value) && value > 0
            ? value
            : fallback;

    private static long ReadLong(string name, long fallback) =>
        long.TryParse(Environment.GetEnvironmentVariable(name), out long value) && value >= 0
            ? value
            : fallback;
}

/// <summary>Fixed inputs for the small virtual-geometry profile used by CI and tuning runs.</summary>
internal sealed record VirtualGeometryBenchmarkProfile
{
    public int GridDivisions { get; init; } = 128;
    public uint Width { get; init; } = 320;
    public uint Height { get; init; } = 180;
    public float CameraDistance { get; init; } = 8;
    public float ErrorThresholdPixels { get; init; } = 0.75f;
    public int MaxResidentPages { get; init; } = 16;
    public int MaxLoadsPerFrame { get; init; } = 2;
    public int WarmupFrames { get; init; } = 15;
    public int MeasuredFrames { get; init; } = 30;
    public int MinimumCoveredPixels { get; init; } = 400;
}
