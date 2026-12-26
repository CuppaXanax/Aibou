namespace Aibou.Rhi;

/// <summary>Timestamp interval for a named GPU pass, relative to the beginning of its GPU frame.</summary>
public readonly struct GpuPassTiming
{
    /// <summary>Gets the pass name.</summary>
    public string Name { get; }

    /// <summary>Gets the command queue that executed the pass.</summary>
    public RhiQueueType Queue { get; }

    /// <summary>Gets the start time in milliseconds relative to the GPU frame start.</summary>
    public double StartMs { get; }

    /// <summary>Gets the duration in milliseconds.</summary>
    public double DurationMs { get; }

    /// <summary>Creates a GPU pass timestamp interval for the graphics queue.</summary>
    public GpuPassTiming(string name, double startMs, double durationMs)
        : this(name, RhiQueueType.Graphics, startMs, durationMs)
    {
    }

    /// <summary>Creates a GPU pass timestamp interval for a specific command queue.</summary>
    public GpuPassTiming(string name, RhiQueueType queue, double startMs, double durationMs)
    {
        Name = name;
        Queue = queue;
        StartMs = startMs;
        DurationMs = durationMs;
    }
}
