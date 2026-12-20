using System.Diagnostics;
using System.Diagnostics.Metrics;
using Aibou.Core.Memory;

namespace Aibou.Core.Diagnostics;

/// <summary>Shared .NET diagnostics for the engine hot path.</summary>
public static class EngineDiagnostics
{
    /// <summary>The OpenTelemetry-compatible meter name.</summary>
    public const string MeterName = "Aibou.Core";
    /// <summary>The activity source name.</summary>
    public const string ActivitySourceName = "Aibou.Core";
    /// <summary>The EventSource name.</summary>
    public const string EventSourceName = "Aibou-Core";

    /// <summary>Gets the engine meter.</summary>
    public static Meter Meter { get; } = new(MeterName);
    /// <summary>Gets the engine activity source.</summary>
    public static ActivitySource ActivitySource { get; } = new(ActivitySourceName);
    /// <summary>Gets the engine EventSource.</summary>
    public static AibouEventSource EventSource => AibouEventSource.Log;

    internal static Histogram<double> FrameDurationMs { get; } =
        Meter.CreateHistogram<double>("aibou.frame.duration", "ms", "CPU frame duration.");
    internal static Counter<long> Frames { get; } =
        Meter.CreateCounter<long>("aibou.frame.count", "{frame}", "Completed engine frames.");
    internal static Counter<long> ManagedAllocatedBytes { get; } =
        Meter.CreateCounter<long>("aibou.frame.managed_allocated", "By", "Managed bytes allocated by frames.");
    internal static UpDownCounter<long> MemoryBytes { get; } =
        Meter.CreateUpDownCounter<long>("aibou.memory.bytes", "By", "Tracked memory changes.");
    internal static Counter<long> MemoryBudgetExceeded { get; } =
        Meter.CreateCounter<long>("aibou.memory.budget_exceeded", "{event}", "Memory budget exceedance events.");
    internal static Counter<long> JobDispatches { get; } =
        Meter.CreateCounter<long>("aibou.jobs.dispatch.count", "{dispatch}", "Parallel job dispatches.");
    internal static Histogram<double> JobWaitDurationMs { get; } =
        Meter.CreateHistogram<double>("aibou.jobs.wait.duration", "ms", "Time spent waiting for parallel jobs.");
    internal static Counter<long> JobGraphNodes { get; } =
        Meter.CreateCounter<long>("aibou.jobs.graph.nodes", "{node}", "Nodes completed by scheduled job graphs.");
    internal static Counter<long> JobGraphFaults { get; } =
        Meter.CreateCounter<long>("aibou.jobs.graph.fault.count", "{fault}", "Faulted job graph executions.");
    internal static Counter<long> JobGraphCancellations { get; } =
        Meter.CreateCounter<long>("aibou.jobs.graph.cancel.count", "{cancellation}", "Cancelled job graph executions.");

    internal static void RecordFrame(in FrameSample sample)
    {
        if (Frames.Enabled)
        {
            Frames.Add(1);
        }

        if (FrameDurationMs.Enabled)
        {
            FrameDurationMs.Record(sample.CpuFrameMs);
        }

        if (sample.ManagedAllocatedBytes != 0 && ManagedAllocatedBytes.Enabled)
        {
            ManagedAllocatedBytes.Add(sample.ManagedAllocatedBytes);
        }

        AibouEventSource.Log.FrameCompleted(
            unchecked((long)sample.FrameIndex),
            sample.CpuFrameMs,
            sample.ManagedAllocatedBytes);
    }

    internal static void RecordMemoryChange(
        MemoryDomain domain,
        long deltaBytes,
        long currentBytes,
        long budgetBytes)
    {
        if (deltaBytes != 0 && MemoryBytes.Enabled)
        {
            MemoryBytes.Add(deltaBytes);
        }

        if (deltaBytes > 0 && budgetBytes > 0 && currentBytes > budgetBytes)
        {
            if (MemoryBudgetExceeded.Enabled)
            {
                MemoryBudgetExceeded.Add(1);
            }

            AibouEventSource.Log.MemoryBudgetExceeded(
                (int)domain,
                currentBytes,
                budgetBytes);
        }
    }

    internal static void RecordJobDispatch(double? waitMilliseconds)
    {
        if (JobDispatches.Enabled)
        {
            JobDispatches.Add(1);
        }

        if (waitMilliseconds is double elapsedMs)
        {
            JobWaitDurationMs.Record(elapsedMs);
        }
    }

    internal static void RecordJobGraphCompletion(int nodeCount, bool faulted, bool cancelled)
    {
        if (JobGraphNodes.Enabled)
        {
            JobGraphNodes.Add(nodeCount);
        }

        if (faulted && JobGraphFaults.Enabled)
        {
            JobGraphFaults.Add(1);
        }

        if (cancelled && JobGraphCancellations.Enabled)
        {
            JobGraphCancellations.Add(1);
        }
    }
}
