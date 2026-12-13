using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

/// <summary>Represents frame profiler middleware.</summary>
public sealed class FrameProfilerMiddleware(FrameProfiler profiler) : IFrameMiddleware
{
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    /// <summary>Performs the invoke operation.</summary>
    public void Invoke(FrameContext context, FrameDelegate next)
    {
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int g0Before = GC.CollectionCount(0);
        int g1Before = GC.CollectionCount(1);
        int g2Before = GC.CollectionCount(2);
        long t0 = Stopwatch.GetTimestamp();

        next(context);

        long t1 = Stopwatch.GetTimestamp();
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        int g0Delta = GC.CollectionCount(0) - g0Before;
        int g1Delta = GC.CollectionCount(1) - g1Before;
        int g2Delta = GC.CollectionCount(2) - g2Before;

        profiler.Record(new FrameSample(
            context.FrameIndex,
            (t1 - t0) * TicksToMs,
            System.Math.Max(0, allocAfter - allocBefore),
            g0Delta, g1Delta, g2Delta));
    }
}
