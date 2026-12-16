using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Aibou.Content;

/// <summary>Metrics and activities emitted by the content pipeline.</summary>
public static class ContentDiagnostics
{
    /// <summary>The content-pipeline meter and activity-source name.</summary>
    public const string InstrumentationName = "Aibou.Content";
    /// <summary>The content-pipeline event source name.</summary>
    public const string EventSourceName = "Aibou-Content";

    /// <summary>Gets the content pipeline meter.</summary>
    public static Meter Meter { get; } = new(InstrumentationName);
    /// <summary>Gets the content pipeline activity source.</summary>
    public static ActivitySource ActivitySource { get; } = new(InstrumentationName);

    internal static readonly Counter<long> Requests = Meter.CreateCounter<long>("aibou.content.load.requests", "{request}");
    internal static readonly Counter<long> CacheHits = Meter.CreateCounter<long>("aibou.content.cache.hits", "{hit}");
    internal static readonly Counter<long> Shared = Meter.CreateCounter<long>("aibou.content.load.shared", "{request}");
    internal static readonly Counter<long> Failures = Meter.CreateCounter<long>("aibou.content.load.failures", "{failure}");
    internal static readonly Counter<long> Cancellations = Meter.CreateCounter<long>("aibou.content.load.cancelled", "{waiter}");
    internal static readonly Counter<long> QueueSaturation = Meter.CreateCounter<long>("aibou.content.load.queue.saturated", "{event}");
    internal static readonly UpDownCounter<long> QueueDepth = Meter.CreateUpDownCounter<long>("aibou.content.load.queue.depth", "{request}");
    internal static readonly Histogram<double> LoadDuration = Meter.CreateHistogram<double>("aibou.content.load.duration", "ms");
    internal static readonly Histogram<double> LoadQueueWaitDuration = Meter.CreateHistogram<double>("aibou.content.load.queue.wait.duration", "ms");
    internal static readonly UpDownCounter<long> UploadQueueDepth = Meter.CreateUpDownCounter<long>("aibou.content.upload.queue.depth", "{ticket}");
    internal static readonly UpDownCounter<long> UploadQueueBytes = Meter.CreateUpDownCounter<long>("aibou.content.upload.queue.bytes", "By");
    internal static readonly UpDownCounter<long> GpuResidentBytes = Meter.CreateUpDownCounter<long>("aibou.content.gpu.resident.bytes", "By");
    internal static readonly Counter<long> UploadOverflow = Meter.CreateCounter<long>("aibou.content.upload.overflow", "{ticket}");
    internal static readonly Counter<long> UploadRecovered = Meter.CreateCounter<long>("aibou.content.upload.recovered", "{ticket}");
    internal static readonly Counter<long> CacheBudgetWarnings = Meter.CreateCounter<long>("aibou.content.cache.budget.warnings", "{warning}");
    internal static readonly Counter<long> CacheBudgetRejections = Meter.CreateCounter<long>("aibou.content.cache.budget.rejections", "{rejection}");
}
