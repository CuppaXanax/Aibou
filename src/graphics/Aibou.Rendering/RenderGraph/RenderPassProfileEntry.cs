namespace Aibou.Rendering.RenderGraph;

/// <summary>CPU and GPU timing breakdown for a render graph pass.</summary>
public readonly struct RenderPassProfileEntry
{
    /// <summary>Gets the pass name.</summary>
    public string PassName { get; }

    /// <summary>Gets the CPU start in milliseconds relative to the frame start.</summary>
    public double CpuStartMs { get; }

    /// <summary>Gets the CPU duration in milliseconds.</summary>
    public double CpuDurationMs { get; }

    /// <summary>Gets the GPU start in milliseconds relative to the GPU frame start.</summary>
    public double GpuStartMs { get; }

    /// <summary>Gets the GPU duration in milliseconds.</summary>
    public double GpuDurationMs { get; }

    /// <summary>Creates a render pass profile entry.</summary>
    public RenderPassProfileEntry(string passName, double cpuStartMs, double cpuDurationMs, double gpuStartMs, double gpuDurationMs)
    {
        PassName = passName;
        CpuStartMs = cpuStartMs;
        CpuDurationMs = cpuDurationMs;
        GpuStartMs = gpuStartMs;
        GpuDurationMs = gpuDurationMs;
    }
}
