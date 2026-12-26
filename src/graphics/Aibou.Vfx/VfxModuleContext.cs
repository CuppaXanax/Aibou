namespace Aibou.Vfx;

/// <summary>Simulation inputs for one invocation of a spawn or update module.</summary>
public readonly ref struct VfxModuleContext
{
    private readonly VfxEffectInstance _instance;
    private readonly ParticleEmitter _emitter;

    internal VfxModuleContext(VfxEffectInstance instance, ParticleEmitter emitter, float baseSize,
        VfxParticleEvent? source)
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
    public VfxParticleEvent? Source { get; }

    /// <summary>Reads a live instance parameter.</summary>
    public T Get<T>(VfxParameter<T> parameter) where T : unmanaged => _instance.Get(parameter);

    /// <summary>Reads the data source currently bound to this instance.</summary>
    public T Get<T>(VfxData<T> data) where T : class => _instance.Get(data);

    /// <summary>Returns a deterministic sample in [0, 1) from this emitter's random stream.</summary>
    public float NextFloat() => _emitter.NextFloat();
}
