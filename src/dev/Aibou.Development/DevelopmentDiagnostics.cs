using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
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
        {
            return default;
        }

        string? kindName = kind.ToString();
        if (recordChanges)
        {
            Changes.Add(1, new KeyValuePair<string, object?>("asset.kind", kindName));
        }

        activity?.SetTag("aibou.asset.kind", kindName);
        long start = recordDuration ? Stopwatch.GetTimestamp() : 0;
        return new ChangeScope(activity, kindName, start, recordDuration);
    }

    internal static Activity? StartReload(AssetKind kind)
    {
        Activity? activity = ActivitySource.StartActivity("Aibou.Development.HotReload.Reload");
        if (activity is not null)
        {
            activity.SetTag("aibou.asset.kind", kind.ToString());
        }

        return activity;
    }

    internal static Activity? StartPushHandshake(HttpListenerRequest request)
    {
        Activity? activity = ActivitySource.StartActivity(
            "Aibou.Development.RemoteAssetPush.Handshake",
            ActivityKind.Server);
        if (activity is null)
        {
            return null;
        }

        activity.SetTag("http.request.method", request.HttpMethod);
        activity.SetTag("url.scheme", request.Url?.Scheme);
        activity.SetTag("server.address", request.Url?.Host);
        activity.SetTag("server.port", request.Url?.Port);
        activity.SetTag("url.path", request.Url?.AbsolutePath);
        return activity;
    }

    internal static void RecordPushHandshakeOutcome(
        Activity? activity,
        int statusCode,
        string outcome,
        Exception? exception = null)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetTag("http.response.status_code", statusCode);
        activity.SetTag("aibou.handshake.outcome", outcome);
        if (exception is not null)
        {
            activity.SetTag("exception.type", exception.GetType().FullName);
        }

        if (outcome != "success")
        {
            activity.SetStatus(ActivityStatusCode.Error, exception?.Message ?? $"HTTP {statusCode}");
        }
    }

    internal static void RecordError(AssetKind kind, Exception exception, Activity? activity)
    {
        if (Errors.Enabled)
        {
            Errors.Add(1, new KeyValuePair<string, object?>("asset.kind", kind.ToString()));
        }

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
