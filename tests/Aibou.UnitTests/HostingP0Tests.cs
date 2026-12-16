using Aibou.Core.Hosting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class HostingP0Tests
{
    [Fact]
    public async Task FactoryLifetimeIsSharedAcrossAliasesButBorrowedValuesSurvive()
    {
        var order = new List<string>();
        using var borrowed = new DisposableSubsystem(() => order.Add("borrowed"));
        var host = AibouHostBuilder.Create()
            .AddSingleton(borrowed)
            .AddSingleton<IEngineSubsystem>(_ => throw new InvalidOperationException("shadowed"))
            .AddSingletonAlias<IEngineSubsystem, DisposableSubsystem>()
            .AddSingleton(_ => new AsyncProbe(order))
            .AddSingletonAlias<IAsyncDisposable, AsyncProbe>()
            .Build();
        Assert.Same(borrowed, host.Services.GetRequiredService<IEngineSubsystem>());
        Assert.Same(host.Services.GetRequiredService<AsyncProbe>(), host.Services.GetRequiredService<IAsyncDisposable>());
        await host.DisposeAsync();
        host.Dispose();
        Assert.Equal(["async"], order);
        Assert.Throws<ObjectDisposedException>(() => host.Tick(0));
        Assert.Throws<ObjectDisposedException>(() => host.Services.GetService<AsyncProbe>());
    }

    [Fact]
    public void FailedStartRollsBackOnlyInitializedSubsystemsAndPreventsRestart()
    {
        var events = new List<string>();
        using var host = AibouHostBuilder.Create()
            .AddSubsystem(_ => new StartupProbe("first", events))
            .AddSubsystem(_ => new StartupProbe("second", events, fail: true))
            .Build();
        Assert.Throws<InvalidOperationException>(host.Start);
        Assert.Throws<InvalidOperationException>(host.Start);
        Assert.Equal(["first", "second", "stop:first"], events);
    }

    private sealed class AsyncProbe(List<string> events) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Task.Yield();
            events.Add("async");
        }
    }

    private sealed class StartupProbe(string name, List<string> events, bool fail = false) : IEngineSubsystem
    {
        public string Name => name;
        public void Initialize(IAibouServiceProvider services)
        {
            events.Add(name);
            if (fail) throw new InvalidOperationException();
        }
        public void Shutdown() => events.Add("stop:" + name);
        public void Tick(FrameContext context) { }
        public void Dispose() { }
    }

    [Fact]
    public void NamedPhasesPreserveStableRegistrationOrderAndAliases()
    {
        var order = new List<string>();
        using IAibouHost host = AibouHostBuilder.Create()
            .AddPhase("Simulation", o => o.Aliases.Add("sim"))
            .AddPhase("Render", o => o.After.Add("sim"))
            .AddSubsystem(_ => new RecordingSubsystem("render", order), "Render")
            .AddSubsystem(_ => new RecordingSubsystem("simulation", order), "sim")
            .Build();

        host.Start();

        Assert.Equal(["simulation", "render"], order);
    }

    [Fact]
    public void PhaseCyclesRollbackCreatedSubsystems()
    {
        var disposed = 0;
        var builder = AibouHostBuilder.Create()
            .AddPhase("A", o => o.After.Add("B"))
            .AddPhase("B", o => o.After.Add("A"))
            .AddSubsystem(_ => new DisposableSubsystem(() => disposed++), "A");

        Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Equal(1, disposed);
    }

    [Fact]
    public void BuilderAndServiceFactoriesAreSingleUseAndDetectCycles()
    {
        var builder = AibouHostBuilder.Create();
        using IAibouHost host = builder.Build();
        Assert.Throws<InvalidOperationException>(() => builder.Build());
        Assert.Throws<InvalidOperationException>(() => builder.AddPhase("later"));

        var cyclic = AibouHostBuilder.Create()
            .AddSingleton<A>(_ => new A())
            .ReplaceSingleton<A>(sp => new A(sp.GetRequiredService<A>()))
            .UseFrameMiddleware(sp =>
            {
                _ = sp.GetRequiredService<A>();
                return new NoopMiddleware();
            });
        Assert.Throws<InvalidOperationException>(() => cyclic.Build());
    }

    private sealed class RecordingSubsystem(string name, List<string> order) : IEngineSubsystem
    {
        public string Name => name;
        public void Initialize(IAibouServiceProvider services) => order.Add(name);
        public void Tick(FrameContext context) { }
        public void Shutdown() { }
        public void Dispose() { }
    }

    private sealed class DisposableSubsystem(Action onDispose) : IEngineSubsystem
    {
        public string Name => "disposable";
        public void Initialize(IAibouServiceProvider services) { }
        public void Tick(FrameContext context) { }
        public void Shutdown() { }
        public void Dispose() => onDispose();
    }

    private sealed class A(A? dependency = null)
    {
        public A? Dependency { get; } = dependency;
    }

    private sealed class NoopMiddleware : IFrameMiddleware
    {
        public void Invoke(FrameContext context, FrameDelegate next) => next(context);
    }
}
