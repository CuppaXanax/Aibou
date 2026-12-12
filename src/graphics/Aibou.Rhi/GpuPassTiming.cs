namespace Aibou.Rhi;

/// <summary>Timestamp interval for a named GPU pass, relative to the beginning of its GPU frame.</summary>
public readonly struct GpuPassTiming
{
    /// <summary>Gets the pass name.</summary>
    public string Name { get; }

    /// <summary>Gets the start time in milliseconds relative to the GPU frame start.</summary>
    public double StartMs { get; }

    /// <summary>Gets the duration in milliseconds.</summary>
    public double DurationMs { get; }

    /// <summary>Creates a GPU pass timestamp interval.</summary>
    public GpuPassTiming(string name, double startMs, double durationMs)
    {
        Name = name;
        StartMs = startMs;
        DurationMs = durationMs;
    }
}
