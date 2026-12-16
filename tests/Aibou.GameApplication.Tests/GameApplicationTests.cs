using Aibou.Core.Hosting;
using Aibou.Extensions.Hosting;
using Aibou.GameApplication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Aibou.GameApplication.Tests;

public sealed class GameApplicationTests
{
    [Fact]
    public async Task GenericHostStartsWhileGameRunsAndStopsBeforeDisposal()
    {
        var ticked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = Host.CreateEmptyApplicationBuilder(null);
        builder.AddAibouGameApplication(game => game.ConfigureHost(host =>
            host.UseFrameMiddleware(_ => new CountingMiddleware(() => ticked.TrySetResult()))));
        using var host = builder.Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await host.StartAsync(timeout.Token);
        await ticked.Task.WaitAsync(timeout.Token);
        await host.StopAsync(timeout.Token);
        var app = host.Services.GetRequiredService<GameApplication>();
        Assert.Throws<InvalidOperationException>(app.Start);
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

    private sealed class CountingSubsystem : IEngineSubsystem
    {
        public string Name => "test";
        public int Ticks { get; private set; }
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) => Ticks++;
        public void Shutdown() { }
        public void Dispose() { }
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
