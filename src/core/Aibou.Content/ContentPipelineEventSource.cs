using System.Diagnostics.Tracing;

namespace Aibou.Content;

[EventSource(Name = ContentDiagnostics.EventSourceName)]
internal sealed class ContentPipelineEventSource : EventSource
{
    internal static readonly ContentPipelineEventSource Log = new();

    [Event(1, Level = EventLevel.Verbose)]
    internal void LoadCompleted(string kind, string uri, double durationMs, bool success)
    {
        if (IsEnabled()) WriteEvent(1, kind, uri, durationMs, success);
    }

    [Event(2, Level = EventLevel.Warning)]
    internal void QueueSaturated(int depth, int capacity)
    {
        if (IsEnabled()) WriteEvent(2, depth, capacity);
    }

    [Event(3, Level = EventLevel.Verbose)]
    internal void UploadQueued(uint assetId, int kind, uint version, long bytes)
    {
        if (IsEnabled()) WriteEvent(3, assetId, kind, version, bytes);
    }
}
