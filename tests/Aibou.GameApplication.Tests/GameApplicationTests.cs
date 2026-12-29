using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Extensions.Hosting;
using Aibou.GameApplication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Aibou.GameApplication.Tests;

public sealed class GameApplicationTests
{
    [Theory]
    [InlineData(false, "Debug", true, "")]
    [InlineData(false, "Release", false, "")]
    [InlineData(true, "Debug", false, "pak://")]
    [InlineData(true, "Release", false, "pak://")]
    public void Application_environment_describes_packaging_and_configuration(
        bool isPackaged,
        string configuration,
        bool isDevelopment,
        string contentPrefix)
    {
        var environment = new GameApplicationEnvironment(isPackaged, configuration);

        Assert.Equal(isPackaged, environment.IsPackaged);
        Assert.Equal(isDevelopment, environment.IsDevelopment);
        Assert.Equal(contentPrefix, environment.ContentPrefix);
    }

    [Fact]
    public void Builder_environment_is_registered_as_a_singleton()
    {
        GameApplicationBuilder builder = GameApplicationBuilder.Create();
        GameApplicationEnvironment environment = builder.Environment;
        using GameApplication app = builder.Build();

        Assert.Same(environment, app.Host.Services.GetRequiredService<GameApplicationEnvironment>());
    }

    [Fact]
    public async Task GenericHostStartsWhileGameRunsAndStopsBeforeDisposal()
    {
        var ticked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var logEvents = new ConcurrentQueue<int>();
        CountingSubsystem? subsystem = null;
        using var loggerProvider = new RecordingLoggerProvider(logEvents);
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Logging.AddProvider(loggerProvider);
        builder.AddAibouGameApplication(game => game.ConfigureHost(host => host
            .AddSubsystem(_ => subsystem = new CountingSubsystem())
            .UseFrameMiddleware(_ => new CountingMiddleware(() => ticked.TrySetResult()))));
        using var host = builder.Build();
        await using var asyncHost = (IAsyncDisposable)host;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await host.StartAsync(timeout.Token);
        await ticked.Task.WaitAsync(timeout.Token);
        await host.StopAsync(timeout.Token);
        var app = host.Services.GetRequiredService<GameApplication>();
        Assert.Throws<InvalidOperationException>(app.Start);
        Assert.Contains(1, logEvents);
        Assert.Contains(2, logEvents);
        await asyncHost.DisposeAsync();
        Assert.Equal(1, subsystem!.ShutdownCalls);
        Assert.Equal(0, subsystem.DisposeCalls);
        Assert.Equal(1, subsystem.DisposeAsyncCalls);
    }

    [Fact]
    public void CommandLineOverridesLayersAndConfiguresTheSimulationClock()
    {
        using var app = GameApplicationBuilder.Create(["--Aibou:FixedDeltaTimeSeconds=0.02"])
            .AddConfigurationLayer(new Dictionary<string, string?> { ["Aibou:FixedDeltaTimeSeconds"] = "0.03" })
            .Build();
        Assert.Equal(0.02f, app.Host.Services.GetRequiredService<Core.Time.SimulationClock>().FixedDeltaTime);
        Assert.Throws<FormatException>(() => GameApplicationBuilder.Create(["--Aibou:MaxDeltaTimeSeconds=bad"]).Build());
    }

    [Fact]
    public void Named_configuration_layers_have_stable_precedence()
    {
        using var app = GameApplicationBuilder.Create()
            .AddConfigurationLayer(GameApplicationConfigLayer.Player, o => o.Name = "player")
            .AddConfigurationLayer(GameApplicationConfigLayer.Engine, o => o.Name = "engine")
            .AddConfigurationLayer(GameApplicationConfigLayer.Platform, o => o.Name = "platform")
            .AddConfigurationLayer(GameApplicationConfigLayer.Development, o => o.Name = "development")
            .AddConfigurationLayer(GameApplicationConfigLayer.Game, o => o.Name = "game")
            .Build();

        Assert.Equal("player", app.Configuration.Name);
        using var commandLine = GameApplicationBuilder.Create(["--Aibou:Name=command-line"])
            .AddConfigurationLayer(GameApplicationConfigLayer.CommandLine, o => o.Name = "deployment")
            .Build();
        Assert.Equal("command-line", commandLine.Configuration.Name);
    }

    [Fact]
    public async Task Generic_host_configuration_layers_override_game_configuration_and_validate_at_start()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Configuration["Aibou:Engine:Name"] = "engine";
        builder.Configuration["Aibou:Game:Name"] = "game-config";
        builder.Configuration["Aibou:Platform:Name"] = "platform";
        builder.Configuration["Aibou:Development:Name"] = "development";
        builder.Configuration["Aibou:Player:Name"] = "player";
        builder.Configuration["Aibou:CommandLine:Name"] = "command-line";
        builder.Configuration["Aibou:MaxDeltaTimeSeconds"] = "0.01";
        int configureCalls = 0;
        int layerCalls = 0;
        builder.AddAibouGameApplication(game =>
        {
            configureCalls++;
            game.AddConfigurationLayer(GameApplicationConfigLayer.Game, o =>
            {
                layerCalls++;
                o.Name = "game-code";
                o.FixedDeltaTimeSeconds = 0.005;
            });
        });

        using var host = builder.Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await host.StartAsync(timeout.Token);
        GameApplication app = host.Services.GetRequiredService<GameApplication>();
        GameApplicationConfiguration options =
            host.Services.GetRequiredService<IOptions<GameApplicationConfiguration>>().Value;
        Assert.Equal(1, configureCalls);
        Assert.Equal(1, layerCalls);
        Assert.Equal("command-line", app.Configuration.Name);
        Assert.Equal(app.Configuration.Name, options.Name);
        Assert.Equal(0.005, app.Configuration.FixedDeltaTimeSeconds);
        Assert.Equal(app.Configuration.FixedDeltaTimeSeconds, options.FixedDeltaTimeSeconds);
        Assert.Equal(0.01, app.Configuration.MaxDeltaTimeSeconds);
        Assert.Equal(app.Configuration.MaxDeltaTimeSeconds, options.MaxDeltaTimeSeconds);
        await host.StopAsync(timeout.Token);

        var invalidBuilder = Host.CreateEmptyApplicationBuilder(null);
        invalidBuilder.Configuration["Aibou:FixedDeltaTimeSeconds"] = "0.5";
        invalidBuilder.Configuration["Aibou:MaxDeltaTimeSeconds"] = "0.1";
        invalidBuilder.AddAibouGameApplication();
        using var invalidHost = invalidBuilder.Build();
        await Assert.ThrowsAsync<OptionsValidationException>(() => invalidHost.StartAsync());
    }

    [Fact]
    public void Options_customization_is_applied_to_the_same_application_snapshot()
    {
        int configurationCalls = 0;
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.Services.Configure<GameApplicationConfiguration>(options => options.Name = "options custom");
        builder.AddAibouGameApplication(game =>
            game.AddConfigurationLayer(o =>
            {
                configurationCalls++;
                o.FixedDeltaTimeSeconds = 0.005;
            }));
        builder.Services.Configure<GameApplicationConfiguration>(options => options.MaxDeltaTimeSeconds = 0.02);

        using var host = builder.Build();
        GameApplication app = host.Services.GetRequiredService<GameApplication>();
        GameApplicationConfiguration options =
            host.Services.GetRequiredService<IOptions<GameApplicationConfiguration>>().Value;

        Assert.Equal(1, configurationCalls);
        Assert.Equal("options custom", app.Configuration.Name);
        Assert.Equal(app.Configuration.Name, options.Name);
        Assert.Equal(app.Configuration.FixedDeltaTimeSeconds, options.FixedDeltaTimeSeconds);
        Assert.Equal(0.02, app.Configuration.MaxDeltaTimeSeconds);
        Assert.Equal(app.Configuration.MaxDeltaTimeSeconds, options.MaxDeltaTimeSeconds);
    }

    [Fact]
    public void Start_checks_host_lifecycle_after_direct_stop_and_disposal()
    {
        using var stopped = GameApplicationBuilder.Create().Build();
        stopped.Start();
        stopped.Host.Stop();
        Assert.Throws<InvalidOperationException>(stopped.Start);
        stopped.Dispose();

        using var disposed = GameApplicationBuilder.Create().Build();
        disposed.Start();
        disposed.Dispose();
        Assert.Throws<ObjectDisposedException>(disposed.Start);
    }

    [Fact]
    public void Startup_is_traced_with_the_effective_application_name()
    {
        Activity? startup = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == EngineDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "Aibou.Application.Startup")
                {
                    startup = activity;
                }
            }
        };
        ActivitySource.AddActivityListener(listener);

        using var app = GameApplicationBuilder.Create()
            .Configure(options => options.Name = "Trace target")
            .Build();
        app.Start();
        app.Start();
        app.Stop();

        Assert.NotNull(startup);
        Assert.Equal("Trace target", startup.GetTagItem("aibou.application.name"));
        Assert.Equal(ActivityStatusCode.Ok, startup.Status);
    }

    [Fact]
    public void Later_configuration_layer_wins_and_is_validated()
    {
        using var app = GameApplicationBuilder.Create()
            .Configure(o => o.Name = "defaults")
            .AddConfigurationLayer(o =>
            {
                o.Name = "release";
                o.FixedDeltaTimeSeconds = 1.0 / 30;
            })
            .Build();

        Assert.Equal("release", app.Configuration.Name);
        Assert.Equal(1.0 / 30, app.Configuration.FixedDeltaTimeSeconds);
    }

    [Fact]
    public void Invalid_configuration_fails_during_build()
    {
        Assert.Throws<InvalidOperationException>(() =>
            GameApplicationBuilder.Create()
                .Configure(o => o.FixedDeltaTimeSeconds = 0)
                .Build());
    }

    [Fact]
    public void Run_frames_drives_host_and_middleware()
    {
        CountingSubsystem? subsystem = null;
        int middlewareCalls = 0;
        using var app = GameApplicationBuilder.Create()
            .ConfigureHost(host => host
                .AddSubsystem(_ => subsystem = new CountingSubsystem())
                .UseFrameMiddleware(_ => new CountingMiddleware(() => middlewareCalls++)))
            .Build();

        app.RunFrames(3);

        Assert.Equal(3, subsystem!.Ticks);
        Assert.Equal(3, middlewareCalls);
        Assert.Equal((ulong)3, app.Host.FrameCount);
    }

    [Fact]
    public void Run_main_verify_pass_writes_camel_case_result()
    {
        string resultPath = CreateResultPath();
        try
        {
            using var app = GameApplicationBuilder.Create(
                    ["--aibou-run", "verify", "--aibou-frames", "2", "--aibou-result", resultPath])
                .ConfigureHost(host => host.AddSingleton<IAibouRunCheck>(
                    new FixedRunCheck(new AibouRunCheckResult(true, "rendered", "6495EDFF"))))
                .Build();

            Assert.Equal(0, app.RunMain());
            using JsonDocument result = JsonDocument.Parse(File.ReadAllText(resultPath));
            Assert.Equal("verify", result.RootElement.GetProperty("mode").GetString());
            Assert.True(result.RootElement.GetProperty("passed").GetBoolean());
            Assert.Equal(2, result.RootElement.GetProperty("frames").GetInt32());
            Assert.Equal("6495EDFF", result.RootElement.GetProperty("firstPixel").GetString());
        }
        finally
        {
            File.Delete(resultPath);
        }
    }

    [Fact]
    public void Run_main_verify_fails_without_checks_and_on_pixel_mismatch()
    {
        using var noChecks = GameApplicationBuilder.Create(["--aibou-run", "verify"]).Build();
        Assert.Equal(1, noChecks.RunMain());

        using var failedCheck = GameApplicationBuilder.Create(["--aibou-run", "verify"])
            .ConfigureHost(host => host.AddSingleton<IAibouRunCheck>(
                new FixedRunCheck(new AibouRunCheckResult(false, "verification failed"))))
            .Build();
        Assert.Equal(1, failedCheck.RunMain());

        using var mismatch = GameApplicationBuilder.Create(
                ["--aibou-run", "verify", "--aibou-expect-pixel", "000000FF"])
            .ConfigureHost(host => host.AddSingleton<IAibouRunCheck>(
                new FixedRunCheck(new AibouRunCheckResult(true, "rendered", "6495EDFF"))))
            .Build();
        Assert.Equal(1, mismatch.RunMain());
    }

    [Fact]
    public void Run_main_verify_records_frame_exception_and_argument_errors_return_two()
    {
        string resultPath = CreateResultPath();
        try
        {
            using var failingFrame = GameApplicationBuilder.Create(
                    ["--aibou-run", "verify", "--aibou-result", resultPath])
                .ConfigureHost(host => host.AddSubsystem(_ => new ThrowingSubsystem()))
                .Build();

            Assert.Equal(1, failingFrame.RunMain());
            using JsonDocument result = JsonDocument.Parse(File.ReadAllText(resultPath));
            Assert.False(result.RootElement.GetProperty("passed").GetBoolean());
            Assert.Contains("frame failed", result.RootElement.GetProperty("error").GetString() ?? string.Empty);
        }
        finally
        {
            File.Delete(resultPath);
        }

        using var invalidArguments = GameApplicationBuilder.Create(["--aibou-frames", "0"]).Build();
        Assert.Equal(2, invalidArguments.RunMain());
    }

    private static string CreateResultPath() =>
        Path.Combine(AppContext.BaseDirectory, $"aibou-verify-{Guid.NewGuid():N}.json");

    private sealed class FixedRunCheck(AibouRunCheckResult result) : IAibouRunCheck
    {
        public string Name => "test";
        public AibouRunCheckResult Verify() => result;
    }

    private sealed class ThrowingSubsystem : IEngineSubsystem
    {
        public string Name => "throwing";
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) => throw new InvalidOperationException("frame failed");
        public void Shutdown() { }
        public void Dispose() { }
    }

    private sealed class RecordingLoggerProvider(ConcurrentQueue<int> events) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new RecordingLogger(events);
        public void Dispose() { }
    }

    private sealed class RecordingLogger(ConcurrentQueue<int> events) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => events.Enqueue(eventId.Id);
    }

    private sealed class CountingSubsystem : IEngineSubsystem, IAsyncDisposable
    {
        public string Name => "test";
        public int Ticks { get; private set; }
        public int ShutdownCalls { get; private set; }
        public int DisposeCalls { get; private set; }
        public int DisposeAsyncCalls { get; private set; }
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) => Ticks++;
        public void Shutdown() => ShutdownCalls++;
        public void Dispose() => DisposeCalls++;
        public ValueTask DisposeAsync()
        {
            DisposeAsyncCalls++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class CountingMiddleware(Action callback) : IFrameMiddleware
    {
        public void Invoke(FrameContext context, FrameDelegate next)
        {
            callback();
            next(context);
        }
    }
}
