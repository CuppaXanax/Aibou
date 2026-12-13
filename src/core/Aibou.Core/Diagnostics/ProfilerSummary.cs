using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

/// <summary>Represents an aggregated summary of frame profiling samples.</summary>
/// <param name="SampleCount">The number of captured frame samples.</param>
/// <param name="AvgFrameMs">The average frame duration in milliseconds.</param>
/// <param name="P50FrameMs">The 50th-percentile frame duration in milliseconds.</param>
/// <param name="P95FrameMs">The 95th-percentile frame duration in milliseconds.</param>
/// <param name="P99FrameMs">The 99th-percentile frame duration in milliseconds.</param>
/// <param name="MaxFrameMs">The maximum frame duration in milliseconds.</param>
/// <param name="TotalManagedAllocatedBytes">The total managed bytes allocated across all samples.</param>
/// <param name="SteadyStateMaxFrameAllocatedBytes">The maximum managed bytes allocated in any steady-state frame.</param>
/// <param name="TotalGen0Collections">The total number of Gen 0 GC collections.</param>
/// <param name="TotalGen1Collections">The total number of Gen 1 GC collections.</param>
/// <param name="TotalGen2Collections">The total number of Gen 2 GC collections.</param>
public readonly record struct ProfilerSummary(
    int SampleCount,
    double AvgFrameMs,
    double P50FrameMs,
    double P95FrameMs,
    double P99FrameMs,
    double MaxFrameMs,
    long TotalManagedAllocatedBytes,
    long SteadyStateMaxFrameAllocatedBytes,
    int TotalGen0Collections,
    int TotalGen1Collections,
    int TotalGen2Collections);
