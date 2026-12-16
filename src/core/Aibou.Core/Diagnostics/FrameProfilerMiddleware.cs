using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

/// <summary>Frame middleware that records CPU timing samples for the wrapped frame pipeline.</summary>
public sealed class FrameProfilerMiddleware(FrameProfiler profiler) : IFrameMiddleware
{
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    /// <summary>Invokes the next frame middleware in the pipeline.</summary>
    public void Invoke([Aibou.Core.Diagnostics.FrameScoped] FrameContext context, FrameDelegate next)
    {
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        int g0Before = GC.CollectionCount(0);
        int g1Before = GC.CollectionCount(1);
        int g2Before = GC.CollectionCount(2);
        long t0 = Stopwatch.GetTimestamp();

        Activity? activity = EngineDiagnostics.ActivitySource.HasListeners()
            ? EngineDiagnostics.ActivitySource.StartActivity("Aibou.Frame")
            : null;
        activity?.SetTag("aibou.frame.index", context.FrameIndex);
        activity?.SetTag("aibou.frame.delta_seconds", context.DeltaTimeSeconds);

        try
        {
            next(context);
        }
        finally
        {
            long t1 = Stopwatch.GetTimestamp();
            long allocAfter = GC.GetAllocatedBytesForCurrentThread();
            int g0Delta = GC.CollectionCount(0) - g0Before;
            int g1Delta = GC.CollectionCount(1) - g1Before;
            int g2Delta = GC.CollectionCount(2) - g2Before;

            var sample = new FrameSample(
                context.FrameIndex,
                (t1 - t0) * TicksToMs,
                System.Math.Max(0, allocAfter - allocBefore),
                g0Delta, g1Delta, g2Delta);
            profiler.Record(sample);
            EngineDiagnostics.RecordFrame(sample);
            activity?.SetTag("aibou.frame.duration_ms", sample.CpuFrameMs);
            activity?.SetTag("aibou.frame.managed_allocated_bytes", sample.ManagedAllocatedBytes);
            activity?.Stop();
        }
    }
}
