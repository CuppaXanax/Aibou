using Aibou.Core.Hosting;
using Aibou.GameApplication;
using Microsoft.Extensions.Logging;
using ZLogger;

namespace Aibou.Extensions.Cysharp;

/// <summary>Optional Cysharp integration. Import ZLinq to use value queries independently of host startup.</summary>
public static class CysharpExtensions
{
    /// <summary>Uses a host-owned ZLogger console factory unless a factory is already registered.</summary>
    /// <param name="builder">The application to configure.</param>
    /// <param name="configureLogging">Replaces the default console setup, for example with a ZLogger file sink.</param>
    /// <returns>The same builder.</returns>
    public static GameApplicationBuilder UseCysharp(this GameApplicationBuilder builder, Action<ILoggingBuilder>? configureLogging = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.HostBuilder.UseCysharp(configureLogging);
        return builder;
    }

    /// <summary>Registers a lazy host-owned logger factory. An existing registration wins and remains under its original ownership.</summary>
    /// <param name="builder">The host to configure.</param>
    /// <param name="configureLogging">Replaces the default ZLogger console setup.</param>
    /// <returns>The same builder.</returns>
    public static AibouHostBuilder UseCysharp(this AibouHostBuilder builder, Action<ILoggingBuilder>? configureLogging = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.TryAddSingleton<ILoggerFactory>(_ => LoggerFactory.Create(configureLogging ?? DefaultLogging));
        return builder;
    }

    private static void DefaultLogging(ILoggingBuilder logging) => logging.AddZLoggerConsole();
}
