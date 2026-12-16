using Aibou.Core.Hosting;

namespace Aibou.GameApplication;

/// <summary>Owns the game host lifetime and provides a deterministic or real-time run loop.</summary>
public sealed class GameApplication : IDisposable, IAsyncDisposable
{
    private readonly GameApplicationConfiguration _configuration;
    private readonly IAibouHost _host;

    internal GameApplication(GameApplicationConfiguration configuration, IAibouHost host)
    {
        _configuration = configuration;
        _host = host;
    }

    /// <summary>Gets the effective application configuration.</summary>
    public GameApplicationConfiguration Configuration => _configuration.Clone();
    /// <summary>Gets the underlying Aibou host.</summary>
    public IAibouHost Host => _host;

    /// <summary>Starts the application host.</summary>
    public void Start() => _host.Start();

    /// <summary>Runs a deterministic number of frames.</summary>
    public void RunFrames(int frameCount) =>
        _host.RunFrames(frameCount, _configuration.FixedDeltaTimeSeconds);

    /// <summary>Runs until cancellation.</summary>
    public void Run(CancellationToken cancellationToken = default)
    {
        Start();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (!_host.IsExitRequested && !cancellationToken.IsCancellationRequested)
        {
            double delta = stopwatch.Elapsed.TotalSeconds;
            stopwatch.Restart();
            _host.Tick(delta > 0 ? delta : _configuration.FixedDeltaTimeSeconds);
        }
    }

    /// <summary>Stops the application host.</summary>
    public void Stop() => _host.Stop();

    /// <inheritdoc />
    public void Dispose() => _host.Dispose();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _host.DisposeAsync();
}
