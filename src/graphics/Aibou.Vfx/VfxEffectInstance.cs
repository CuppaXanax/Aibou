using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.Vfx;

/// <summary>A single-threaded CPU simulation with independent parameters, pools, random streams and event storage.</summary>
public sealed class VfxEffectInstance : IWorldOriginShiftListener
{
    private readonly object[] _values;
    private readonly ParticleEmitter[] _emitters;
    private readonly (EventRoute Route, VfxParticleEvent Source)[] _queue;
    private readonly Action<VfxParticleEvent> _route;
    private uint _seed;
    private Action<VfxParticleEvent>? _observer;
    private int _source;
    private int _queued;
    private int _remaining;
    private double _accumulator;
    private bool _stepping;

    /// <summary>Creates a standalone simulation. Use <see cref="VfxSystem.AddEffect"/> for automatic stepping.</summary>
    public VfxEffectInstance(VfxEffect effect, uint seed = 0x12345678u)
    {
        ArgumentNullException.ThrowIfNull(effect);
        Effect = effect;
        _route = Route;
        _queue = new (EventRoute, VfxParticleEvent)[effect.MaxEvents];
        _values = new object[effect.Parameters.Length];
        for (int i = 0; i < _values.Length; i++)
        {
            _values[i] = effect.Parameters[i]();
        }

        _emitters = new ParticleEmitter[effect.Plans.Length];
        if (seed == 0)
        {
            seed = 0x9E3779B9u;
        }
        _seed = seed;

        for (int i = 0; i < _emitters.Length; i++)
        {
            _emitters[i] = new ParticleEmitter(this, effect.Plans[i], seed);
            seed = unchecked(seed + 0x9E3779B9u);
        }
    }

    /// <summary>Gets the compiled effect.</summary>
    public VfxEffect Effect { get; }

    /// <summary>Gets emitters in authoring order. Do not individually step, emit or register these with another system.</summary>
    public ReadOnlySpan<ParticleEmitter> Emitters => _emitters;

    /// <summary>Gets the number of completed fixed steps.</summary>
    public long Tick { get; private set; }

    /// <summary>Gets the total requested particles dropped by pool and spawn limits since reset.</summary>
    public long DroppedSpawns { get; private set; }

    /// <summary>Gets the number of subemitter requests discarded at the event limit since reset.</summary>
    public long DroppedEvents { get; private set; }

    /// <summary>Gets a particle emitter by its original case-sensitive name.</summary>
    public ParticleEmitter GetEmitter(string name)
    {
        for (int i = 0; i < _emitters.Length; i++)
        {
            if (Effect.Plans[i].Descriptor.Name == name)
            {
                return _emitters[i];
            }
        }

        throw new KeyNotFoundException(name);
    }

    /// <summary>Retrieves an instance parameter.</summary>
    public T Get<T>(VfxParameter<T> parameter) where T : unmanaged => Slot(parameter).Value;

    /// <summary>Returns this instance's data source.</summary>
    public T Get<T>(VfxData<T> data) where T : class => (T)_values[DataIndex(data)];

    /// <summary>Replaces a data source between simulation steps, without transferring ownership.</summary>
    public void Bind<T>(VfxData<T> data, T source) where T : class
    {
        ArgumentNullException.ThrowIfNull(source);
        EnsureIdle();
        _values[DataIndex(data)] = source;
    }

    private int DataIndex<T>(VfxData<T> data) where T : class
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Layout != Effect.Layout || data.Index >= _values.Length)
        {
            throw new ArgumentException("Data source not declared for this effect.", nameof(data));
        }
        return data.Index;
    }

    /// <summary>Updates an instance parameter without boxing.</summary>
    public void Set<T>(VfxParameter<T> parameter, T value) where T : unmanaged => Slot(parameter).Value = value;

    /// <summary>Advances by elapsed seconds. Routed spawns run breadth-first after regular emission each tick.</summary>
    public void Step(float deltaTime, Action<VfxParticleEvent>? onEvent = null)
    {
        if (!float.IsFinite(deltaTime) || deltaTime <= 0f)
        {
            return;
        }

        EnsureIdle();
        _stepping = true;
        _observer = onEvent;
        try
        {
            // Accumulate in tick units; allow for the float rounding of a frame at a tick boundary.
            double ticks = (double)deltaTime / Effect.FixedDeltaTime;
            _accumulator += ticks;
            double whole = Math.Floor(_accumulator + Math.Clamp(1e-7 * ticks, 1e-7, 1e-4));
            _accumulator = Math.Max(0d, _accumulator - whole);
            int steps = (int)Math.Min(whole, Effect.MaxSteps);
            for (int i = 0; i < steps; i++)
            {
                RunTick();
                Tick++;
            }
        }
        finally
        {
            _observer = null;
            _stepping = false;
        }
    }

    /// <summary>Restarts the timeline and random streams, preserving parameters and emitter configuration.</summary>
    public void Reset()
    {
        Reset(_seed);
    }

    /// <summary>Restarts the timeline and random streams with a specific seed.</summary>
    public void Reset(uint seed)
    {
        EnsureIdle();
        _accumulator = 0;
        Tick = DroppedSpawns = DroppedEvents = 0;
        _seed = seed == 0u ? 0x9E3779B9u : seed;
        uint emitterSeed = _seed;
        foreach (var emitter in _emitters)
        {
            emitter.ResetSeed(emitterSeed);
            emitterSeed = unchecked(emitterSeed + 0x9E3779B9u);
        }
    }

    /// <summary>Pre-rolls the effect deterministically from its seed using the effect's fixed step.</summary>
    public void Warmup(float seconds, float fixedStep)
    {
        if (!float.IsFinite(seconds) || seconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        if (!float.IsFinite(fixedStep) || fixedStep <= 0f || MathF.Abs(fixedStep - Effect.FixedDeltaTime) > 1e-6f)
        {
            throw new ArgumentOutOfRangeException(nameof(fixedStep), "The warmup step must match the effect's compiled fixed step.");
        }
        ScrubTo(seconds);
    }

    /// <summary>Replays from the original seed to a deterministic fixed-step timeline position.</summary>
    public void ScrubTo(double targetTime)
    {
        if (!double.IsFinite(targetTime) || targetTime < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(targetTime));
        }
        EnsureIdle();
        Reset(_seed);
        long steps = (long)Math.Floor(targetTime / Effect.FixedDeltaTime + 1e-9d);
        if (steps > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(targetTime), "The requested replay exceeds the supported tick count.");
        }
        _stepping = true;
        try
        {
            for (long i = 0; i < steps; i++)
            {
                _remaining = Effect.MaxSpawns;
                _queued = 0;
                for (_source = 0; _source < _emitters.Length; _source++)
                {
                    _emitters[_source].StepCore(Effect.FixedDeltaTime, _route);
                }
                for (int queuedIndex = 0; queuedIndex < _queued; queuedIndex++)
                {
                    var (route, source) = _queue[queuedIndex];
                    _source = route.Target;
                    ParticleEmitter target = _emitters[_source];
                    if (target.IsPlaying)
                    {
                        target.EmitCore(route.Count, _route, source, route.InheritVelocity);
                    }
                }
                Tick++;
            }
        }
        finally
        {
            _stepping = false;
        }
    }

    /// <summary>Shifts the world-space pools and floors together.</summary>
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        EnsureIdle();
        foreach (var emitter in _emitters)
        {
            emitter.OnOriginShifted(localShiftDelta, in newOrigin);
        }
    }

    internal int Reserve(long count, int available)
    {
        int allowed = Math.Min(_remaining, available);
        _remaining -= allowed;
        DroppedSpawns += count - allowed;
        return allowed;
    }

    private StrongBox<T> Slot<T>(VfxParameter<T> parameter) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(parameter);
        if (parameter.Layout != Effect.Layout || parameter.Index >= _values.Length)
        {
            throw new ArgumentException("Parameter not declared for this effect.", nameof(parameter));
        }

        return (StrongBox<T>)_values[parameter.Index];
    }

    private void EnsureIdle()
    {
        if (_stepping)
        {
            throw new InvalidOperationException("Effect simulation is not reentrant.");
        }
    }

    private void RunTick()
    {
        _remaining = Effect.MaxSpawns;
        _queued = 0;
        for (_source = 0; _source < _emitters.Length; _source++)
        {
            _emitters[_source].StepCore(Effect.FixedDeltaTime, _route);
        }

        // Never recycle a consumed slot this tick: even cyclic graphs have bounded fan-out.
        for (int i = 0; i < _queued; i++)
        {
            var (route, source) = _queue[i];
            _source = route.Target;
            var target = _emitters[_source];
            if (target.IsPlaying)
            {
                target.EmitCore(route.Count, _route, source, route.InheritVelocity);
            }
        }
    }

    private void Route(VfxParticleEvent particleEvent)
    {
        foreach (var route in Effect.Plans[_source].Routes)
        {
            if (route.Kind != particleEvent.Kind)
            {
                continue;
            }

            if (_queued == _queue.Length)
            {
                DroppedEvents++;
            }
            else
            {
                _queue[_queued++] = (route, particleEvent);
            }
        }

        _observer?.Invoke(particleEvent);
    }
}
