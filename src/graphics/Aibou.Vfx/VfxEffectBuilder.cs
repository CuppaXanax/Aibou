using System.Runtime.CompilerServices;

namespace Aibou.Vfx;

/// <summary>Authors an ordered set of CPU emitters with shared typed parameters and fixed-step budgets.</summary>
public sealed class VfxEffectBuilder
{
    private readonly object _layout = new();
    private readonly List<Func<object>> _parameters = [];
    private readonly List<VfxEmitterBuilder> _emitters = [];
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private float _step = 1f / 60f;
    private int _maxSteps = 8;
    private int _maxSpawns = 4096;
    private int _maxEvents = 1024;

    /// <summary>Creates a data source for each instance. The caller owns the lifetime of the returned objects.</summary>
    public VfxData<T> Data<T>(Func<T> create) where T : class
    {
        ArgumentNullException.ThrowIfNull(create);
        var handle = new VfxData<T>(_layout, _parameters.Count);
        _parameters.Add(() => create() ?? throw new InvalidOperationException("A VFX data factory returned null."));
        return handle;
    }

    /// <summary>Declares a value initialized independently for each instance.</summary>
    public VfxParameter<T> Parameter<T>(T initialValue) where T : unmanaged
    {
        var handle = new VfxParameter<T>(_layout, _parameters.Count);
        _parameters.Add(() => new StrongBox<T>(initialValue));
        return handle;
    }

    /// <summary>Sets the fixed interval and maximum catch-up steps per call. Excess whole steps are discarded.</summary>
    public VfxEffectBuilder FixedStep(float seconds, int maxSteps = 8)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSteps);
        if (!float.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }

        _step = seconds;
        _maxSteps = maxSteps;
        return this;
    }

    /// <summary>Limits total spawn reservations and queued subemitter requests per tick across all emitters.</summary>
    public VfxEffectBuilder Budget(int maxSpawns, int maxEvents)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxSpawns);
        ArgumentOutOfRangeException.ThrowIfNegative(maxEvents);
        _maxSpawns = maxSpawns;
        _maxEvents = maxEvents;
        return this;
    }

    /// <summary>Adds a uniquely named emitter. Names are case sensitive and routing may use forward references.</summary>
    public VfxEffectBuilder Emitter(string name, Action<VfxEmitterBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var emitter = new VfxEmitterBuilder(name, _layout);
        configure(emitter);
        _indices.Add(name, _emitters.Count);
        _emitters.Add(emitter);
        return this;
    }

    /// <summary>Resolves event routes and snapshots descriptors, curves and module order.</summary>
    public VfxEffect Build()
    {
        if (_emitters.Count == 0)
        {
            throw new InvalidOperationException("An effect needs at least one emitter.");
        }

        var plans = new EmitterPlan[_emitters.Count];
        for (int i = 0; i < plans.Length; i++)
        {
            plans[i] = _emitters[i].Compile(_indices, _step);
        }

        return new VfxEffect(_layout, [.. _parameters], plans, _step, _maxSteps, _maxSpawns, _maxEvents);
    }
}
