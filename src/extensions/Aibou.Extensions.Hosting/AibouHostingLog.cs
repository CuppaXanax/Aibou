using Microsoft.Extensions.Logging;

namespace Aibou.Extensions.Hosting;

internal static partial class AibouHostingLog
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Aibou application '{ApplicationName}' starting.")]
    internal static partial void ApplicationStarting(ILogger logger, string applicationName);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Aibou application '{ApplicationName}' stopped.")]
    internal static partial void ApplicationStopped(ILogger logger, string applicationName);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Error,
        Message = "Aibou application '{ApplicationName}' failed.")]
    internal static partial void ApplicationFailed(ILogger logger, string applicationName, Exception exception);
}
