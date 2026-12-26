using Aibou.Rhi;

namespace Aibou.Rendering.RenderGraph;

/// <summary>One executed render pass in a capture, including CPU and GPU timing data.</summary>
public readonly struct RenderGraphPassCapture
{
    internal RenderGraphPassCapture(
        int passIndex,
        string name,
        int viewIndex,
        RenderPassStage stage,
        int order,
        RenderPassScope scope,
        RhiQueueType queue,
        double cpuStartMs,
        double cpuDurationMs,
        double gpuStartMs,
        double gpuDurationMs)
        : this(
            passIndex, name, viewIndex, stage, order, scope, queue,
            cpuStartMs, cpuDurationMs, gpuStartMs, gpuDurationMs,
            gpuDurationMs > 0 || gpuStartMs > 0)
    {
    }

    internal RenderGraphPassCapture(
        int passIndex,
        string name,
        int viewIndex,
        RenderPassStage stage,
        int order,
        RenderPassScope scope,
        RhiQueueType queue,
        double cpuStartMs,
        double cpuDurationMs,
        double gpuStartMs,
        double gpuDurationMs,
        bool hasGpuTiming)
    {
        PassIndex = passIndex;
        Name = name;
        ViewIndex = viewIndex;
        Stage = stage;
        Order = order;
        Scope = scope;
        Queue = queue;
        CpuStartMs = cpuStartMs;
        CpuDurationMs = cpuDurationMs;
        GpuStartMs = gpuStartMs;
        GpuDurationMs = gpuDurationMs;
        HasGpuTiming = hasGpuTiming;
    }

    /// <summary>Gets the sorted graph pass index.</summary>
    public int PassIndex { get; }
    /// <summary>Gets the pass display name.</summary>
    public string Name { get; }
    /// <summary>Gets the screen-view index, or -1 for shared passes.</summary>
    public int ViewIndex { get; }
    /// <summary>Gets the pass execution stage.</summary>
    public RenderPassStage Stage { get; }
    /// <summary>Gets the pass ordering value within its stage.</summary>
    public int Order { get; }
    /// <summary>Gets the pass execution scope.</summary>
    public RenderPassScope Scope { get; }
    /// <summary>Gets the queue that recorded this pass.</summary>
    public RhiQueueType Queue { get; }
    /// <summary>Gets the CPU start time relative to the frame start, in milliseconds.</summary>
    public double CpuStartMs { get; }
    /// <summary>Gets the CPU command-recording duration, in milliseconds.</summary>
    public double CpuDurationMs { get; }
    /// <summary>Gets the GPU start time relative to the completed GPU frame start, in milliseconds.</summary>
    public double GpuStartMs { get; }
    /// <summary>Gets the GPU execution duration, in milliseconds, or zero when timing is unavailable.</summary>
    public double GpuDurationMs { get; }
    /// <summary>Gets whether real GPU timestamp data was available for this pass.</summary>
    public bool HasGpuTiming { get; }
}
