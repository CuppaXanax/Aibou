using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>CPU and GPU timing breakdown for a render graph pass.</summary>
public readonly struct RenderPassProfileEntry
{
    /// <summary>Gets the pass name.</summary>
    public string PassName { get; }

    /// <summary>Gets the pass index in the sorted graph, or -1 when not associated with a graph execution.</summary>
    public int PassIndex { get; }

    /// <summary>Gets the screen-view index, or -1 for shared passes.</summary>
    public int ViewIndex { get; }

    /// <summary>Gets the command queue that recorded the pass.</summary>
    public RhiQueueType Queue { get; }

    /// <summary>Gets the CPU start in milliseconds relative to the frame start.</summary>
    public double CpuStartMs { get; }

    /// <summary>Gets the CPU duration in milliseconds.</summary>
    public double CpuDurationMs { get; }

    /// <summary>Gets the GPU start in milliseconds relative to the GPU frame start.</summary>
    public double GpuStartMs { get; }

    /// <summary>Gets the GPU duration in milliseconds.</summary>
    public double GpuDurationMs { get; }

    /// <summary>Gets whether real GPU timestamp data was available for this pass.</summary>
    public bool HasGpuTiming { get; }

    /// <summary>Creates a render pass profile entry.</summary>
    public RenderPassProfileEntry(string passName, double cpuStartMs, double cpuDurationMs, double gpuStartMs, double gpuDurationMs)
        : this(passName, cpuStartMs, cpuDurationMs, gpuStartMs, gpuDurationMs, -1, -1, RhiQueueType.Graphics, gpuDurationMs > 0 || gpuStartMs > 0)
    {
    }

    internal RenderPassProfileEntry(
        string passName,
        double cpuStartMs,
        double cpuDurationMs,
        double gpuStartMs,
        double gpuDurationMs,
        int passIndex,
        int viewIndex,
        RhiQueueType queue,
        bool hasGpuTiming)
    {
        PassName = passName;
        CpuStartMs = cpuStartMs;
        CpuDurationMs = cpuDurationMs;
        GpuStartMs = gpuStartMs;
        GpuDurationMs = gpuDurationMs;
        PassIndex = passIndex;
        ViewIndex = viewIndex;
        Queue = queue;
        HasGpuTiming = hasGpuTiming;
    }
}
