using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

public sealed class AibouHostBuilder : IAibouServiceCollection
{
    private readonly Dictionary<Type, List<Func<IAibouServiceProvider, object>>> _factories = new();
    private readonly List<Func<IAibouServiceProvider, IEngineSubsystem>> _subsystemFactories = new();
    private readonly List<Func<IAibouServiceProvider, IFrameMiddleware>> _middlewareFactories = new();
    private nuint _frameArenaBytes = 8 * 1024 * 1024; // 8 MiB default per-frame transient arena

    public static AibouHostBuilder Create() => new();

    public AibouHostBuilder ConfigureFrameArena(nuint capacityBytes)
    {
        _frameArenaBytes = capacityBytes;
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

        var sp = new AibouServiceProvider(_factories);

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
        return new AibouHost(sp, budgets, arena, subsystems, middlewares);
    }
}
