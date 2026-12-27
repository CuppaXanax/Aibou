namespace Aibou.VFX;

/// <summary>Simulation inputs for one invocation of a spawn or update module.</summary>
public readonly ref struct VFXModuleContext
{
    private readonly VFXEffectInstance _instance;
    private readonly ParticleEmitter _emitter;

    internal VFXModuleContext(VFXEffectInstance instance, ParticleEmitter emitter, float baseSize,
        VFXParticleEvent? source)
    {
        _instance = instance;
        _emitter = emitter;
        BaseSize = baseSize;
        Source = source;
    }

    /// <summary>Gets the fixed step in seconds.</summary>
    public float DeltaTime => _instance.Effect.FixedDeltaTime;

    /// <summary>Gets the zero-based simulation tick.</summary>
    public long Tick => _instance.Tick;

    /// <summary>Gets the sampled particle size before lifetime scaling.</summary>
    public float BaseSize { get; }

    /// <summary>Gets the triggering event for routed spawns; otherwise null.</summary>
    public VFXParticleEvent? Source { get; }

    /// <summary>Reads a live instance parameter.</summary>
    public T Get<T>(VFXParameter<T> parameter) where T : unmanaged => _instance.Get(parameter);

    /// <summary>Reads the data source currently bound to this instance.</summary>
    public T Get<T>(VFXData<T> data) where T : class => _instance.Get(data);

    /// <summary>Returns a deterministic sample in [0, 1) from this emitter's random stream.</summary>
    public float NextFloat() => _emitter.NextFloat();
}
