using Aibou.Core.Jobs;
using Aibou.Core.Memory;
using Aibou.Core.Time;

namespace Aibou.Core.Hosting;

/// <summary>Collects registrations for one host and compiles its frame pipeline at build time.</summary>
public sealed class AibouHostBuilder : IAibouServiceCollection
{
    private readonly Dictionary<Type, List<Func<IAibouServiceProvider, object>>> _factories = new();
    private readonly List<SubsystemRegistration> _subsystems = new();
    private readonly Dictionary<string, HostPhaseOptions> _phases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _phaseOrder = new();
    private readonly Dictionary<string, string> _phaseAliases = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(Type Type, Func<IAibouServiceProvider, object> Factory)> _middlewareFactories = new();
    private readonly List<IAibouPlugin> _plugins = new();
    private readonly HashSet<string> _pluginNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<object> _borrowedInstances = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MemoryDomain, MemoryBudgetPolicy> _memoryBudgetOverrides = new();
    private nuint _frameArenaBytes = 8 * 1024 * 1024; // 8 MiB default per-frame transient arena
    private MemoryProfile _memoryProfile = MemoryProfile.Default;
    private bool _buildAttempted;

    /// <summary>Creates an independent builder with the default memory profile.</summary>
    public static AibouHostBuilder Create() => new();

    /// <summary>Sets the transient arena capacity in bytes. Its allocations expire at the next tick.</summary>
    public AibouHostBuilder ConfigureFrameArena(nuint capacityBytes)
    {
        EnsureNotBuilt();
        ArgumentOutOfRangeException.ThrowIfZero(capacityBytes);
        _frameArenaBytes = capacityBytes;
        return this;
    }

    /// <summary>Configures the host memory budget profile.</summary>
    public AibouHostBuilder ConfigureMemoryProfile(MemoryProfile profile)
    {
        EnsureNotBuilt();
        _memoryProfile = profile;
        return this;
    }

    /// <summary>Overrides the profile limits for one memory domain in this host.</summary>
    public AibouHostBuilder ConfigureMemoryBudget(MemoryDomain domain, MemoryBudgetPolicy policy)
    {
        EnsureNotBuilt();
        if ((uint)domain >= (uint)MemoryDomain.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(domain));
        }

        ArgumentNullException.ThrowIfNull(policy);
        _memoryBudgetOverrides[domain] = policy;
        return this;
    }

    /// <summary>Adds job scheduler.</summary>
    public AibouHostBuilder AddJobScheduler(int? workerCount = null)
    {
        AddSingleton(_ => new JobScheduler(workerCount));
        return this;
    }

    /// <summary>Registers a plugin for configuration when the host is built.</summary>
    public AibouHostBuilder UsePlugin<TPlugin>() where TPlugin : class, IAibouPlugin, new() =>
        UsePlugin(new TPlugin());

    /// <summary>Registers a plugin for configuration when the host is built.</summary>
    public AibouHostBuilder UsePlugin(IAibouPlugin plugin)
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(plugin);
        if (!_pluginNames.Add(plugin.Name))
        {
            return this; // Idempotent: ignore duplicate plugin registration
        }
        _plugins.Add(plugin);
        plugin.Configure(this);
        return this;
    }

    /// <summary>Registers a borrowed instance. The caller remains responsible for its disposal.</summary>
    public AibouHostBuilder AddSingleton<TService>(TService instance) where TService : class
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(instance);
        _borrowedInstances.Add(instance);
        RegisterFactory(typeof(TService), _ => instance);
        return this;
    }

    /// <summary>Registers a lazy, host-owned singleton. Single resolution uses the last registration; enumeration preserves all registrations.</summary>
    public AibouHostBuilder AddSingleton<TService>(Func<IAibouServiceProvider, TService> factory) where TService : class
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(factory);
        RegisterFactory(typeof(TService), sp => factory(sp));
        return this;
    }

    /// <summary>Adds a singleton only when no registration for the service exists.</summary>
    public bool TryAddSingleton<TService>(Func<IAibouServiceProvider, TService> factory) where TService : class
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(factory);
        if (_factories.ContainsKey(typeof(TService)))
        {
            return false;
        }

        AddSingleton(factory);
        return true;
    }

    /// <summary>Replaces all singleton registrations for a service.</summary>
    public AibouHostBuilder ReplaceSingleton<TService>(Func<IAibouServiceProvider, TService> factory) where TService : class
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(factory);
        _factories.Remove(typeof(TService));
        AddSingleton(factory);
        return this;
    }

    /// <summary>Adds an alias whose resolution returns the registered target instance.</summary>
    public AibouHostBuilder AddSingletonAlias<TService, TTarget>()
        where TService : class
        where TTarget : class, TService
    {
        return AddSingleton<TService>(sp => sp.GetRequiredService<TTarget>());
    }

    /// <summary>Declares a named phase and its ordering constraints.</summary>
    public AibouHostBuilder AddPhase(string name, Action<HostPhaseOptions>? configure = null)
    {
        EnsureNotBuilt();
        ValidatePhaseName(name);
        if (_phases.ContainsKey(name) || _phaseAliases.ContainsKey(name))
        {
            throw new InvalidOperationException($"Host phase '{name}' is already registered.");
        }

        var options = new HostPhaseOptions();
        configure?.Invoke(options);
        ValidatePhaseOptions(name, options);
        foreach (string alias in options.Aliases)
        {
            if (_phases.ContainsKey(alias) || _phaseAliases.ContainsKey(alias))
            {
                throw new InvalidOperationException($"Host phase alias '{alias}' is already registered.");
            }
        }
        _phases.Add(name, options);
        _phaseOrder.Add(name);
        foreach (string alias in options.Aliases)
        {
            _phaseAliases.Add(alias, name);
        }

        return this;
    }

    /// <summary>Adds a phase when it has not already been declared.</summary>
    public bool TryAddPhase(string name, Action<HostPhaseOptions>? configure = null)
    {
        EnsureNotBuilt();
        ValidatePhaseName(name);
        if (_phases.ContainsKey(name) || _phaseAliases.ContainsKey(name))
        {
            return false;
        }

        AddPhase(name, configure);
        return true;
    }

    /// <summary>Declares an alias for an existing phase.</summary>
    public AibouHostBuilder AddPhaseAlias(string alias, string phase)
    {
        EnsureNotBuilt();
        ValidatePhaseName(alias);
        string target = ResolvePhase(phase);
        if (!_phases.ContainsKey(target))
        {
            throw new InvalidOperationException($"Host phase '{phase}' is not registered.");
        }

        if (_phases.ContainsKey(alias) || _phaseAliases.ContainsKey(alias))
        {
            throw new InvalidOperationException($"Host phase alias '{alias}' is already registered.");
        }

        _phaseAliases.Add(alias, target);
        return this;
    }

    /// <summary>Adds subsystem.</summary>
    public AibouHostBuilder AddSubsystem<TSubsystem>(Func<IAibouServiceProvider, TSubsystem> factory)
        where TSubsystem : class, IEngineSubsystem
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(factory);
        RegisterSubsystem(factory, "Default", int.MinValue);
        return this;
    }

    /// <summary>Adds a subsystem in a named phase.</summary>
    public AibouHostBuilder AddSubsystem<TSubsystem>(
        Func<IAibouServiceProvider, TSubsystem> factory,
        string phase,
        int executionOrder = 0)
        where TSubsystem : class, IEngineSubsystem
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(factory);
        string resolvedPhase = ResolveOrCreatePhase(phase);
        RegisterSubsystem(factory, resolvedPhase, executionOrder);
        return this;
    }

    private void RegisterSubsystem<T>(Func<IAibouServiceProvider, T> factory, string phase, int order)
        where T : class, IEngineSubsystem
    {
        Func<IAibouServiceProvider, object> registration = sp => factory(sp);
        RegisterFactory(typeof(T), registration);
        _subsystems.Add(new SubsystemRegistration(typeof(T), registration, phase, _subsystems.Count, order));
    }

    /// <summary>Constructs host-owned middleware at build time. Earlier registrations wrap later registrations.</summary>
    public AibouHostBuilder UseFrameMiddleware<TMiddleware>(Func<IAibouServiceProvider, TMiddleware> factory)
        where TMiddleware : class, IFrameMiddleware
    {
        EnsureNotBuilt();
        ArgumentNullException.ThrowIfNull(factory);
        Func<IAibouServiceProvider, object> registration = sp => factory(sp);
        RegisterFactory(typeof(TMiddleware), registration);
        _middlewareFactories.Add((typeof(TMiddleware), registration));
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

    /// <summary>Freezes registrations, orders subsystems and returns an unstarted host. Build attempts cannot be retried.</summary>
    public IAibouHost Build()
    {
        EnsureNotBuilt();
        var budgets = new MemoryBudgetTracker();
        budgets.ApplyProfile(_memoryProfile);
        foreach (var pair in _memoryBudgetOverrides)
        {
            budgets.SetPolicy(pair.Key, pair.Value);
        }

        AddSingleton(budgets);
        if (!_factories.ContainsKey(typeof(SimulationClock)))
        {
            AddSingleton(new SimulationClock());
        }
        AddSingleton<IReadOnlyList<IAibouPlugin>>(_plugins.AsReadOnly());
        _buildAttempted = true;

        var sp = new AibouServiceProvider(_factories, _borrowedInstances);
        var created = new List<IEngineSubsystem>(_subsystems.Count);
        try
        {
            var clock = sp.GetRequiredService<SimulationClock>();
            foreach (var entry in _subsystems)
            {
                created.Add((IEngineSubsystem)sp.Resolve(entry.Factory, entry.Type));
            }

            var phaseOrder = ResolvePhaseOrder();
            var phaseRanks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < phaseOrder.Count; i++)
            {
                phaseRanks[phaseOrder[i]] = i;
            }

            var indexed = created.Select((subsystem, index) => (subsystem, index, registration: _subsystems[index]))
                .OrderBy(x => phaseRanks[x.registration.Phase], Comparer<int>.Default)
                .ThenBy(x => x.registration.Order == int.MinValue ? x.subsystem.ExecutionOrder : x.registration.Order)
                .ThenBy(x => x.registration.Index)
                .Select(x => x.subsystem)
                .ToArray();
            return BuildHost(sp, budgets, clock, indexed);
        }
        catch (Exception buildError)
        {
            try
            { sp.Dispose(); }
            catch (Exception cleanupError) { throw new AggregateException(buildError, cleanupError); }
            throw;
        }
    }

    private AibouHost BuildHost(AibouServiceProvider sp, MemoryBudgetTracker budgets, SimulationClock clock, IEngineSubsystem[] subsystems)
    {

        var middlewares = new IFrameMiddleware[_middlewareFactories.Count];
        for (int i = 0; i < _middlewareFactories.Count; i++)
        {
            middlewares[i] = (IFrameMiddleware)sp.Resolve(_middlewareFactories[i].Factory, _middlewareFactories[i].Type);
        }

        var arena = new LinearArena(_frameArenaBytes, 64, budgets, MemoryDomain.UnmanagedArena);
        try
        { return new AibouHost(sp, budgets, clock, arena, subsystems, middlewares); }
        catch
        {
            arena.Dispose();
            throw;
        }
    }

    private List<string> ResolvePhaseOrder()
    {
        EnsureDefaultPhase();
        var names = _phaseOrder.ToArray();
        var indegree = names.ToDictionary(x => x, _ => 0, StringComparer.OrdinalIgnoreCase);
        var edges = names.ToDictionary(x => x, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var pair in _phases)
        {
            foreach (string after in pair.Value.After)
            {
                AddEdge(ResolvePhase(after), pair.Key, edges, indegree);
            }

            foreach (string before in pair.Value.Before)
            {
                AddEdge(pair.Key, ResolvePhase(before), edges, indegree);
            }
        }
        var ready = new List<string>(names.Where(n => indegree[n] == 0));
        var result = new List<string>(names.Length);
        while (ready.Count > 0)
        {
            string current = ready[0];
            ready.RemoveAt(0);
            result.Add(current);
            foreach (string next in edges[current])
            {
                if (--indegree[next] == 0)
                {
                    int insert = 0;
                    while (insert < ready.Count && IndexOfPhase(ready[insert]) < IndexOfPhase(next))
                    {
                        insert++;
                    }

                    ready.Insert(insert, next);
                }
            }
        }
        if (result.Count != names.Length)
        {
            throw new InvalidOperationException("Host phase ordering contains a cycle.");
        }

        return result;
    }

    private static void AddEdge(string from, string to, Dictionary<string, List<string>> edges, Dictionary<string, int> indegree)
    {
        if (!edges.TryGetValue(from, out List<string>? outgoing) || !indegree.TryGetValue(to, out int degree))
        {
            throw new InvalidOperationException($"Unknown host phase '{from}' or '{to}'.");
        }

        if (!outgoing.Contains(to, StringComparer.OrdinalIgnoreCase))
        {
            outgoing.Add(to);
            indegree[to] = degree + 1;
        }
    }
    private string ResolveOrCreatePhase(string phase)
    {
        ValidatePhaseName(phase);
        if (_phases.ContainsKey(phase))
        {
            return phase;
        }
        if (_phaseAliases.TryGetValue(phase, out string? target))
        {
            return target;
        }
        AddPhase(phase);
        return phase;
    }
    private string ResolvePhase(string phase) => _phaseAliases.TryGetValue(phase, out string? target) ? target : phase;
    private int IndexOfPhase(string name) => _phaseOrder.FindIndex(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
    private void EnsureDefaultPhase()
    {
        if (!_phases.TryGetValue("Default", out _))
        {
            _phases.Add("Default", new HostPhaseOptions());
            _phaseOrder.Add("Default");
        }
    }
    private static void ValidatePhaseName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Phase name is required.", nameof(name));
        }
    }
    private static void ValidatePhaseOptions(string name, HostPhaseOptions options)
    {
        ValidatePhaseList(name, options.After, nameof(options.After));
        ValidatePhaseList(name, options.Before, nameof(options.Before));
        ValidatePhaseList(name, options.Aliases, nameof(options.Aliases));
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string alias in options.Aliases)
        {
            if (!aliases.Add(alias) || string.Equals(alias, name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Host phase alias '{alias}' is invalid or duplicated.");
            }
        }
    }
    private static void ValidatePhaseList(string phase, IEnumerable<string> values, string property)
    {
        foreach (string? value in values)
        {
            if (value is null)
            {
                throw new ArgumentException($"Phase '{phase}' contains a null value in {property}.");
            }

            ValidatePhaseName(value);
        }
    }
    private void EnsureNotBuilt()
    {
        if (_buildAttempted)
        {
            throw new InvalidOperationException("An AibouHostBuilder can only be built or configured once.");
        }
    }
    private sealed record SubsystemRegistration(Type Type, Func<IAibouServiceProvider, object> Factory, string Phase, int Index, int Order);
}
