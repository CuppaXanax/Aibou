using System.Diagnostics;
using System.Diagnostics.Metrics;
using Aibou.Core.Reload;

namespace Aibou.Development;

internal static class DevelopmentDiagnostics
{
    private static readonly Meter Meter = new("Aibou.Development");
    private static readonly ActivitySource ActivitySource = new("Aibou.Development");
    private static readonly Counter<long> Changes = Meter.CreateCounter<long>(
        "aibou.development.reload.change",
        "{change}",
        "Hot reload changes processed.");
    private static readonly Counter<long> Errors = Meter.CreateCounter<long>(
        "aibou.development.reload.error",
        "{error}",
        "Hot reload failures.");
    private static readonly Histogram<double> ChangeDurationMs = Meter.CreateHistogram<double>(
        "aibou.development.reload.duration",
        "ms",
        "Synchronous hot reload change processing duration.");

    internal static ChangeScope BeginChange(AssetKind kind)
    {
        bool recordChanges = Changes.Enabled;
        bool recordDuration = ChangeDurationMs.Enabled;
        Activity? activity = ActivitySource.StartActivity("Aibou.Development.HotReload");
        if (!recordChanges && !recordDuration && activity is null)
            return default;

        string? kindName = kind.ToString();
        if (recordChanges)
            Changes.Add(1, new KeyValuePair<string, object?>("asset.kind", kindName));

        activity?.SetTag("aibou.asset.kind", kindName);
        long start = recordDuration ? Stopwatch.GetTimestamp() : 0;
        return new ChangeScope(activity, kindName, start, recordDuration);
    }

    internal static Activity? StartReload(AssetKind kind)
    {
        Activity? activity = ActivitySource.StartActivity("Aibou.Development.HotReload.Reload");
        if (activity is not null)
            activity.SetTag("aibou.asset.kind", kind.ToString());
        return activity;
    }

    internal static void RecordError(AssetKind kind, Exception exception, Activity? activity)
    {
        if (Errors.Enabled)
            Errors.Add(1, new KeyValuePair<string, object?>("asset.kind", kind.ToString()));
        activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
        activity?.SetTag("exception.type", exception.GetType().FullName);
    }

    internal readonly struct ChangeScope(
        Activity? activity,
        string? kindName,
        long startTimestamp,
        bool recordDuration) : IDisposable
    {
        public void Dispose()
        {
            activity?.Stop();
            if (recordDuration)
            {
                ChangeDurationMs.Record(
                    Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds,
                    new KeyValuePair<string, object?>("asset.kind", kindName!));
            }
        }
    }
}
