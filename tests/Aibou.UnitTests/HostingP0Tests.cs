using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Reload;
using Aibou.Core.Time;
using Aibou.Development;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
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
            if (fail)
            {
                throw new InvalidOperationException();
            }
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

    [Fact]
    public async Task EnumerableRegistrationsRemainDistinctOrderedAndSingleResolutionUsesWinner()
    {
        var created = new List<string>();
        var builder = AibouHostBuilder.Create()
            .AddSingleton<IProbe>(_ =>
            {
                created.Add("first");
                return new Probe("first");
            })
            .AddSingleton<IProbe>(_ =>
            {
                created.Add("second");
                return new Probe("second");
            });

        Assert.False(builder.TryAddSingleton<IProbe>(_ => throw new InvalidOperationException("must not register")));
        using IAibouHost host = builder.Build();

        Assert.Equal("second", host.Services.GetRequiredService<IProbe>().Name);
        Assert.Equal(["second"], created);
        Assert.Equal(["first", "second"], host.Services.GetServices<IProbe>().Select(service => service.Name));
        Assert.Equal(["second", "first"], created);
        await host.DisposeAsync();
    }

    [Fact]
    public void TryAddAndReplaceHaveExplicitCollectionSemantics()
    {
        var builder = AibouHostBuilder.Create();
        Assert.True(builder.TryAddSingleton<IProbe>(_ => new Probe("default")));
        Assert.False(builder.TryAddSingleton<IProbe>(_ => new Probe("ignored")));
        builder.ReplaceSingleton<IProbe>(_ => new Probe("replacement"));

        using IAibouHost host = builder.Build();

        Assert.Equal("replacement", host.Services.GetRequiredService<IProbe>().Name);
        Assert.Equal(["replacement"], host.Services.GetServices<IProbe>().Select(service => service.Name));
    }

    [Fact]
    public void FixedStepOwnershipRejectsASecondDriverWithoutReplacingTheOwner()
    {
        var clock = new SimulationClock();
        var owner = new object();
        var contender = new object();

        Assert.True(clock.TryClaimFixedStepDriver(owner));
        Assert.True(clock.TryClaimFixedStepDriver(owner));
        Assert.False(clock.TryClaimFixedStepDriver(contender));
        Assert.True(clock.IsFixedStepDriver(owner));
        Assert.False(clock.IsFixedStepDriver(contender));
    }

    [Fact]
    public void HostOwnsSchedulerAcrossRepeatedLifetimes()
    {
        for (int i = 0; i < 2; i++)
        {
            var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 1).Build();
            var scheduler = host.Services.GetRequiredService<JobScheduler>();

            host.Dispose();
            host.Dispose();

            Assert.Throws<ObjectDisposedException>(() =>
                scheduler.DispatchParallelFor(1, 1, static (_, _, _) => { }));
        }
    }

    [Fact]
    public void HostDisposesGraphicsPassesAndDevelopmentWatchersExactlyOnce()
    {
        var builder = AibouHostBuilder.Create()
            .AddSingleton<IRhiDevice>(_ => new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = new NullWebGpuBridge() }))
            .AddRenderGraph()
            .AddRenderPass(static _ => new DisposablePass())
            .AddDevelopmentHotReload(options =>
            {
                options.ContentRoot = Environment.CurrentDirectory;
                options.EnableMetadataUpdates = false;
            });
        using var host = builder.Build();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        var watcher = Assert.IsType<FileSystemChangeSource>(Assert.Single(host.Services.GetServices<IChangeSource>()));
        host.Start();

        Assert.True(watcher.IsWatching);
        var pass = Assert.Single(renderer.RenderGraphPasses.OfType<DisposablePass>());

        host.Dispose();
        host.Dispose();

        Assert.Equal(1, pass.DisposeCount);
        Assert.False(watcher.IsWatching);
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

    private interface IProbe
    {
        string Name { get; }
    }

    private sealed record Probe(string Name) : IProbe;

    private sealed class DisposablePass : IRenderPass, IDisposable
    {
        public string Name => nameof(DisposablePass);
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public int DisposeCount { get; private set; }
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) { }
        public void Dispose() => DisposeCount++;
    }
}
