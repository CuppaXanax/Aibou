using System.Diagnostics.Tracing;

namespace Aibou.Core.Diagnostics;

/// <summary>EventSource events emitted by the engine diagnostics layer.</summary>
[EventSource(Name = EngineDiagnostics.EventSourceName)]
public sealed class AibouEventSource : EventSource
{
    /// <summary>The process-wide event source instance.</summary>
    public static AibouEventSource Log { get; } = new();

    private AibouEventSource()
    {
    }

    /// <summary>Emits a completed frame event.</summary>
    [Event(1, Level = EventLevel.Verbose)]
    public void FrameCompleted(long frameIndex, double durationMs, long managedAllocatedBytes)
    {
        if (IsEnabled())
        {
            WriteEvent(1, frameIndex, durationMs, managedAllocatedBytes);
        }
    }

    /// <summary>Emits a memory budget exceedance event.</summary>
    [Event(2, Level = EventLevel.Warning)]
    public void MemoryBudgetExceeded(int domain, long currentBytes, long budgetBytes)
    {
        if (IsEnabled())
        {
            WriteEvent(2, domain, currentBytes, budgetBytes);
        }
    }
}
