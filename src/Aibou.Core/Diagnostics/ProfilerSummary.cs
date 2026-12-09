using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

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
