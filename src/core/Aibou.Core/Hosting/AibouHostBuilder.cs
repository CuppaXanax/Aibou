using Aibou.Core.Jobs;
using Aibou.Core.Memory;
using Aibou.Core.Time;

namespace Aibou.Core.Hosting;

public sealed class AibouHostBuilder : IAibouServiceCollection
{
    private readonly Dictionary<Type, List<Func<IAibouServiceProvider, object>>> _factories = new();
    private readonly List<Func<IAibouServiceProvider, IEngineSubsystem>> _subsystemFactories = new();
    private readonly List<Func<IAibouServiceProvider, IFrameMiddleware>> _middlewareFactories = new();
    private readonly List<IAibouPlugin> _plugins = new();
    private readonly HashSet<string> _pluginNames = new(StringComparer.OrdinalIgnoreCase);
    private nuint _frameArenaBytes = 8 * 1024 * 1024; // 8 MiB default per-frame transient arena

    public static AibouHostBuilder Create() => new();

    public AibouHostBuilder ConfigureFrameArena(nuint capacityBytes)
    {
        _frameArenaBytes = capacityBytes;
        return this;
    }

    public AibouHostBuilder AddJobScheduler(int? workerCount = null)
    {
        AddSingleton(_ => new JobScheduler(workerCount));
        return this;
    }

    public AibouHostBuilder UsePlugin<TPlugin>() where TPlugin : class, IAibouPlugin, new() =>
        UsePlugin(new TPlugin());

    public AibouHostBuilder UsePlugin(IAibouPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (!_pluginNames.Add(plugin.Name))
        {
            return this; // Idempotent: ignore duplicate plugin registration
        }
        _plugins.Add(plugin);
        plugin.Configure(this);
        return this;
    }

    public AibouHostBuilder AddSingleton<TService>(TService instance) where TService : class
    {
        RegisterFactory(typeof(TService), _ => instance);
        return this;
    }

    public AibouHostBuilder AddSingleton<TService>(Func<IAibouServiceProvider, TService> factory) where TService : class
    {
        RegisterFactory(typeof(TService), sp => factory(sp));
        return this;
    }

    public AibouHostBuilder AddSubsystem<TSubsystem>(Func<IAibouServiceProvider, TSubsystem> factory)
        where TSubsystem : class, IEngineSubsystem
    {
        // Cache single instance so both GetRequiredService<TSubsystem>() and subsystem loop share it.
        TSubsystem? cached = null;
        TSubsystem Resolve(IAibouServiceProvider sp) => cached ??= factory(sp);
        RegisterFactory(typeof(TSubsystem), Resolve);
        _subsystemFactories.Add(Resolve);
        return this;
    }

    public AibouHostBuilder UseFrameMiddleware<TMiddleware>(Func<IAibouServiceProvider, TMiddleware> factory)
        where TMiddleware : class, IFrameMiddleware
    {
        TMiddleware? cached = null;
        TMiddleware Resolve(IAibouServiceProvider sp) => cached ??= factory(sp);
        RegisterFactory(typeof(TMiddleware), Resolve);
        _middlewareFactories.Add(Resolve);
        return this;
    }

    IAibouServiceCollection IAibouServiceCollection.AddSingleton<TService>(TService instance) => AddSingleton(instance);
    IAibouServiceCollection IAibouServiceCollection.AddSingleton<TService>(Func<IAibouServiceProvider, TService> factory) => AddSingleton(factory);
    IAibouServiceCollection IAibouServiceCollection.AddSubsystem<TSubsystem>(Func<IAibouServiceProvider, TSubsystem> factory) => AddSubsystem(factory);
    IAibouServiceCollection IAibouServiceCollection.UseFrameMiddleware<TMiddleware>(Func<IAibouServiceProvider, TMiddleware> factory) => UseFrameMiddleware(factory);

    private void RegisterFactory(Type type, Func<IAibouServiceProvider, object> factory)
    {
        if (!_factories.TryGetValue(type, out var list))
        {
            list = new List<Func<IAibouServiceProvider, object>>(2);
            _factories[type] = list;
        }
        list.Add(factory);
    }

    public IAibouHost Build()
    {
        var budgets = new MemoryBudgetTracker();
        AddSingleton(budgets);
        if (!_factories.ContainsKey(typeof(SimulationClock)))
        {
            AddSingleton(new SimulationClock());
        }
        AddSingleton<IReadOnlyList<IAibouPlugin>>(_plugins.AsReadOnly());

        var sp = new AibouServiceProvider(_factories);
        var clock = sp.GetRequiredService<SimulationClock>();

        var subsystems = new IEngineSubsystem[_subsystemFactories.Count];
        for (int i = 0; i < _subsystemFactories.Count; i++)
        {
            subsystems[i] = _subsystemFactories[i](sp);
        }
        Array.Sort(subsystems, static (a, b) => a.ExecutionOrder.CompareTo(b.ExecutionOrder));

        var middlewares = new IFrameMiddleware[_middlewareFactories.Count];
        for (int i = 0; i < _middlewareFactories.Count; i++)
        {
            middlewares[i] = _middlewareFactories[i](sp);
        }

        var arena = new LinearArena(_frameArenaBytes, 64, budgets, MemoryDomain.UnmanagedArena);
        return new AibouHost(sp, budgets, clock, arena, subsystems, middlewares);
    }
}
