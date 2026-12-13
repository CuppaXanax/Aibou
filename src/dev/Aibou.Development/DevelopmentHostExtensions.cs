using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Host builder extensions that wire development-only local and remote hot reload into an <see cref="AibouHostBuilder"/>.
/// </summary>
public static class DevelopmentHostExtensions
{
    /// <summary>
    /// Registers development-only hot reload change sources (local filesystem watcher, .NET metadata updates,
    /// and optional remote WebSocket push receiver) along with <see cref="ReloadPumpMiddleware"/>.
    /// </summary>
    /// <param name="builder">The host builder to configure.</param>
    /// <param name="configure">Optional configuration callback for <see cref="DevelopmentHotReloadOptions"/>.</param>
    /// <returns>The configured <see cref="AibouHostBuilder"/>.</returns>
    public static AibouHostBuilder AddDevelopmentHotReload(
        this AibouHostBuilder builder,
        Action<DevelopmentHotReloadOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new DevelopmentHotReloadOptions();
        configure?.Invoke(options);

        var ownedDisposables = new List<IDisposable>(2);

        builder.AddSingleton(options);

        if (options.EnableMetadataUpdates)
        {
            builder.AddSingleton<IChangeSource>(_ => new MetadataUpdateChangeSource());
        }

        builder.AddSingleton<IChangeSource>(sp =>
        {
            string? contentRoot = options.ContentRoot ?? sp.GetService<ContentSystemOptions>()?.ContentRoot;
            var source = new FileSystemChangeSource(contentRoot ?? string.Empty, options.DebounceWindow);
            ownedDisposables.Add(source);
            return source;
        });

        if (options.RemoteEndpoint is not null)
        {
            builder.AddSingleton<IChangeSource>(_ =>
            {
                var remote = new RemoteChangeSource(options.RemoteEndpoint, options.RemoteReconnectDelay);
                remote.Start();
                ownedDisposables.Add(remote);
                return remote;
            });
        }

        builder.AddSubsystem(_ => new DevelopmentHotReloadLifecycleSubsystem(ownedDisposables));

        builder.UseFrameMiddleware(sp => new ReloadPumpMiddleware(
            sp.GetServices<IChangeSource>(),
            sp.GetService<IContentManager>(),
            sp.GetServices<IChangeSink>(),
            options.OnReloadError));

        return builder;
    }

    private sealed class DevelopmentHotReloadLifecycleSubsystem : IEngineSubsystem
    {
        private readonly List<IDisposable> _disposables;
        private bool _disposed;

        public string Name => "Aibou.Development.HotReload";
        public int ExecutionOrder => int.MaxValue;

        public DevelopmentHotReloadLifecycleSubsystem(List<IDisposable> disposables)
        {
            _disposables = disposables;
        }

        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) { }
        public void Shutdown() { }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            for (int i = 0; i < _disposables.Count; i++)
            {
                _disposables[i].Dispose();
            }

            _disposables.Clear();
        }
    }
}
