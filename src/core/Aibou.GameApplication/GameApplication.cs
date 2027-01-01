using System.Diagnostics;
using System.Text.Json;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.GameApplication;

/// <summary>Owns the game host lifetime and provides a deterministic or real-time run loop.</summary>
public sealed class GameApplication : IDisposable, IAsyncDisposable
{
    private readonly GameApplicationConfiguration _configuration;
    private readonly IAibouHost _host;
    private static readonly TimeSpan SessionResponseTimeout = TimeSpan.FromSeconds(30);
    private readonly AibouRunArgumentException? _runArgumentException;
    private readonly SessionRecording? _replay;
    private bool _started;

    internal GameApplication(
        GameApplicationConfiguration configuration,
        IAibouHost host,
        AibouRunArgumentException? runArgumentException = null,
        SessionRecording? replay = null)
    {
        _configuration = configuration;
        _host = host;
        _runArgumentException = runArgumentException;
        _replay = replay;
    }

    /// <summary>Gets the effective application configuration.</summary>
    public GameApplicationConfiguration Configuration => _configuration.Clone();
    /// <summary>Gets the underlying Aibou host.</summary>
    public IAibouHost Host => _host;

    /// <summary>Starts the application host and records a startup activity.</summary>
    public void Start()
    {
        if (_started)
        {
            _host.Start();
            return;
        }
        using Activity? activity = EngineDiagnostics.ActivitySource.StartActivity("Aibou.Application.Startup");
        activity?.SetTag("aibou.application.name", _configuration.Name);
        try
        {
            _host.Start();
            _started = true;
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            throw;
        }
    }

    /// <summary>Runs a deterministic number of frames.</summary>
    public void RunFrames(int frameCount)
    {
        Start();
        _host.RunFrames(frameCount, _configuration.FixedDeltaTimeSeconds);
    }

    /// <summary>Runs until cancellation.</summary>
    public void Run(CancellationToken cancellationToken = default)
    {
        Start();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (!_host.IsExitRequested && !cancellationToken.IsCancellationRequested)
        {
            double delta = stopwatch.Elapsed.TotalSeconds;
            stopwatch.Restart();
            _host.Tick(delta > 0 ? Math.Min(delta, 0.25) : _configuration.FixedDeltaTimeSeconds);
        }
    }

    /// <summary>Runs the configured process mode and returns its process exit code.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "RunMain is the process boundary and maps unhandled application exceptions to a nonzero exit code.")]
    public int RunMain(CancellationToken cancellationToken = default)
    {
        if (_runArgumentException is not null)
        {
            Console.Error.WriteLine(_runArgumentException.Message);
            return 2;
        }

        AibouRunOptions options = _host.Services.GetRequiredService<AibouRunOptions>();
        if (options.Mode == AibouRunMode.Verify)
        {
            return RunVerify();
        }

        try
        {
            if (options.Mode == AibouRunMode.Session)
            {
                RunSession(options.SessionName!, cancellationToken);
            }
            else
            {
                Run(cancellationToken);
            }
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private void RunSession(string pipeName, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("Session mode needs a desktop platform.");
        }

        // Open the pipe before starting the game, so a client can be told why startup failed.
        using var server = new SessionServer(pipeName);
        var runner = new SessionRunner(this, _replay);
        runner.Start();
        while (!runner.Ended)
        {
            SessionCall call;
            try
            {
                call = server.Take(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            call.Respond(runner.Execute(call.Request, call.CancellationToken));
            call.Delivered.Wait(SessionResponseTimeout, CancellationToken.None);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Verify mode must record startup, frame, check, and result-file failures as its process result.")]
    private int RunVerify()
    {
        AibouRunOptions options = _host.Services.GetRequiredService<AibouRunOptions>();
        List<VerifyCheck> checks = [];
        string? error = null;
        string? firstPixel = null;
        int frames = 0;
        ulong initialFrame = _host.FrameCount;
        Stopwatch stopwatch = Stopwatch.StartNew();

        try
        {
            Start();
            _host.RunFrames(options.Frames, _configuration.FixedDeltaTimeSeconds);
            frames = checked((int)(_host.FrameCount - initialFrame));

            IReadOnlyList<IAibouRunCheck> runChecks = _host.Services.GetServices<IAibouRunCheck>();
            foreach (IAibouRunCheck check in runChecks)
            {
                try
                {
                    AibouRunCheckResult result = check.Verify();
                    checks.Add(new VerifyCheck(check.Name, result.Passed, result.Detail));
                    firstPixel ??= result.FirstPixel;
                }
                catch (Exception exception)
                {
                    checks.Add(new VerifyCheck(check.Name, false, exception.Message));
                }
            }

            if (runChecks.Count == 0)
            {
                checks.Add(new VerifyCheck("run checks", false, "no run checks registered; add a renderer"));
            }
        }
        catch (Exception exception)
        {
            frames = checked((int)(_host.FrameCount - initialFrame));
            error = exception.Message;
        }

        if (options.ExpectedFirstPixel is not null &&
            !string.Equals(options.ExpectedFirstPixel, firstPixel, StringComparison.Ordinal))
        {
            string actual = firstPixel ?? "unavailable";
            checks.Add(new VerifyCheck(
                "first pixel",
                false,
                $"expected first pixel {options.ExpectedFirstPixel}, actual {actual}"));
        }

        stopwatch.Stop();
        VerifyResult resultFile = new(
            "verify",
            error is null && checks.Count > 0 && checks.All(static check => check.Passed),
            frames,
            stopwatch.Elapsed.TotalMilliseconds,
            firstPixel,
            checks,
            error);

        try
        {
            if (options.ResultPath is not null)
            {
                string path = Path.GetFullPath(options.ResultPath);
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                File.WriteAllText(path, JsonSerializer.Serialize(resultFile, VerifyResultJsonContext.Default.VerifyResult));
            }
        }
        catch (Exception exception)
        {
            error = exception.Message;
            resultFile = resultFile with { Passed = false, Error = error };
        }

        if (!resultFile.Passed)
        {
            string failure;
            if (error is not null)
            {
                failure = $"application: {error}";
            }
            else if (checks.FirstOrDefault(static check => !check.Passed) is { } failed)
            {
                failure = $"{failed.Name}: {failed.Detail}";
            }
            else
            {
                failure = "run checks: no run checks registered; add a renderer";
            }

            Console.Error.WriteLine($"Aibou verify FAILED: {failure.ReplaceLineEndings(" ")}");
            return 1;
        }

        Console.WriteLine(firstPixel is null
            ? "Aibou verify passed."
            : $"Aibou verify passed. First pixel: {firstPixel}");
        return 0;
    }

    /// <summary>Stops the application host.</summary>
    public void Stop()
    {
        try
        { _host.Stop(); }
        finally { _started = false; }
    }

    /// <inheritdoc />
    public void Dispose() => _host.Dispose();

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _host.DisposeAsync();
}
