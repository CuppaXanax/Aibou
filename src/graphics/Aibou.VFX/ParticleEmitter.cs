using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Core.Math;

namespace Aibou.VFX;

/// <summary>
/// Deterministic, zero-allocation CPU particle emitter with preallocated swap-remove pool,
/// shape sampling, bursts, curve evaluation, turbulence, and optional ground-plane bounce.
/// </summary>
public sealed class ParticleEmitter : IWorldOriginShiftListener
{
    private readonly VFXParticle[] _particles;
    private readonly float[] _baseSizes;
    private readonly int[] _burstCyclesEmitted;
    private readonly VFXEffectInstance? _owner;
    private readonly EmitterPlan? _plan;
    private uint _seed;
    private uint _rngState;
    private float _emissionAccumulator;

    /// <summary>
    /// Initializes a new <see cref="ParticleEmitter"/> with a preallocated pool sized to <see cref="VFXEmitterDescriptor.MaxParticles"/>.
    /// </summary>
    /// <param name="descriptor">Emitter configuration descriptor.</param>
    /// <param name="seed">Deterministic PRNG seed (zero is remapped to a non-zero seed).</param>
    public ParticleEmitter(VFXEmitterDescriptor descriptor, uint seed = 0x12345678u)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        Descriptor = descriptor;
        int capacity = Math.Max(1, descriptor.MaxParticles);
        _particles = new VFXParticle[capacity];
        _baseSizes = new float[capacity];
        _burstCyclesEmitted = descriptor.Bursts.Length > 0 ? new int[descriptor.Bursts.Length] : [];
        _seed = _rngState = seed == 0u ? 0x9E3779B9u : seed;
    }

    internal ParticleEmitter(VFXEffectInstance owner, EmitterPlan plan, uint seed)
        : this(plan.Descriptor.Snapshot(), seed)
    {
        _owner = owner;
        _plan = plan;
        EnableFloorCollision = plan.Floor.HasValue;
        FloorY = plan.Floor.GetValueOrDefault();
        BounceRestitution = plan.Restitution;
    }

    /// <summary>Gets the emitter configuration descriptor.</summary>
    public VFXEmitterDescriptor Descriptor { get; }

    /// <summary>Gets or sets the emitter world position.</summary>
    public Vector3 Position { get; set; }

    /// <summary>Gets or sets the emitter world rotation.</summary>
    public Quaternion Rotation { get; set; } = Quaternion.Identity;

    /// <summary>Gets or sets a value indicating whether the emitter actively spawns new particles.</summary>
    public bool IsPlaying { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether particles collide and bounce against the horizontal plane at <see cref="FloorY"/>.</summary>
    public bool EnableFloorCollision { get; set; }

    /// <summary>Gets or sets the Y coordinate of the optional ground-plane collider.</summary>
    public float FloorY { get; set; }

    /// <summary>Gets or sets the bounce restitution coefficient in <c>[0, 1]</c> used on floor collisions.</summary>
    public float BounceRestitution { get; set; } = 0.5f;

    /// <summary>Gets the elapsed emitter time in seconds within the current cycle.</summary>
    public float ElapsedTime { get; private set; }

    /// <summary>Gets the number of currently active particles.</summary>
    public int ActiveCount { get; private set; }

    /// <summary>Gets the maximum number of particles this emitter pool can hold.</summary>
    public int Capacity => _particles.Length;

    /// <summary>Gets a contiguous read-only view of all currently active particles.</summary>
    public ReadOnlySpan<VFXParticle> ActiveParticles => _particles.AsSpan(0, ActiveCount);

    /// <summary>
    /// Advances particle simulation and emission by <paramref name="deltaTime"/> seconds with zero steady-state allocations.
    /// </summary>
    /// <param name="deltaTime">Simulation time step in seconds.</param>
    /// <param name="onEvent">Optional callback invoked on particle spawn, collision, and death events.</param>
    public void Step(float deltaTime, Action<VFXParticleEvent>? onEvent = null)
    {
        EnsureStandalone();
        StepCore(deltaTime, onEvent);
    }

    /// <summary>Advances simulation while scaling only continuous emission for the selected LOD tier.</summary>
    public void Step(float deltaTime, float emissionRateScale, Action<VFXParticleEvent>? onEvent = null)
    {
        EnsureStandalone();
        StepCore(deltaTime, onEvent, emissionRateScale);
    }

    internal void StepCore(float deltaTime, Action<VFXParticleEvent>? onEvent, float emissionRateScale = 1f)
    {
        if (deltaTime <= 0f || !float.IsFinite(deltaTime))
        {
            return;
        }

        SimulateActiveParticles(deltaTime, onEvent);

        if (IsPlaying)
        {
            EmitForStep(deltaTime, onEvent, Math.Clamp(float.IsFinite(emissionRateScale) ? emissionRateScale : 0f, 0f, 1f));
        }
    }

    /// <summary>
    /// Immediately spawns up to <paramref name="count"/> particles, clamped to remaining pool capacity.
    /// </summary>
    /// <param name="count">Number of particles to spawn.</param>
    /// <param name="onEvent">Optional callback invoked for each spawned particle.</param>
    public void Emit(int count, Action<VFXParticleEvent>? onEvent = null)
    {
        EnsureStandalone();
        EmitCore(count, onEvent);
    }

    internal void EmitCore(long count, Action<VFXParticleEvent>? onEvent,
        VFXParticleEvent? source = null, float inheritVelocity = 0f)
    {
        if (count <= 0)
        {
            return;
        }

        int available = (int)Math.Min(count, Capacity - ActiveCount);
        int allowed = _owner?.Reserve(count, available) ?? available;
        for (int i = 0; i < allowed; i++)
        {
            SpawnParticle(onEvent, source, inheritVelocity);
        }
    }

    internal void EnsureStandalone()
    {
        if (_owner is not null)
        {
            throw new InvalidOperationException("Advance effect emitters through their owning effect instance.");
        }
    }

    /// <summary>
    /// Clears all active particles and resets elapsed time and burst tracking without allocating.
    /// </summary>
    public void Reset()
    {
        _rngState = _seed;

        Array.Clear(_particles, 0, ActiveCount);
        ActiveCount = 0;
        ElapsedTime = 0f;
        _emissionAccumulator = 0f;
        Array.Clear(_burstCyclesEmitted, 0, _burstCyclesEmitted.Length);
    }

    /// <summary>Restarts this emitter with a specific deterministic random seed.</summary>
    public void Reset(uint seed)
    {
        EnsureStandalone();
        _seed = seed == 0u ? 0x9E3779B9u : seed;
        Reset();
    }

    internal void ResetSeed(uint seed)
    {
        _seed = seed == 0u ? 0x9E3779B9u : seed;
        Reset();
    }

    /// <summary>Pre-rolls this emitter from its seed using a fixed integration step.</summary>
    public void Warmup(float seconds, float fixedStep)
    {
        EnsureStandalone();
        ValidateTimeline(seconds, fixedStep);
        Reset();
        int steps = (int)MathF.Floor(seconds / fixedStep + 1e-6f);
        for (int i = 0; i < steps; i++)
        {
            StepCore(fixedStep, null);
        }
    }

    /// <summary>Deterministically replays this emitter from its seed to the requested time.</summary>
    public void ScrubTo(double targetTime, float fixedStep)
    {
        EnsureStandalone();
        if (!double.IsFinite(targetTime) || targetTime < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(targetTime));
        }
        ValidateTimeline((float)Math.Min(targetTime, float.MaxValue), fixedStep);
        Reset();
        long steps = (long)Math.Floor(targetTime / fixedStep + 1e-6d);
        for (long i = 0; i < steps; i++)
        {
            StepCore(fixedStep, null);
        }
    }

    private static void ValidateTimeline(float seconds, float fixedStep)
    {
        if (!float.IsFinite(seconds) || seconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        if (!float.IsFinite(fixedStep) || fixedStep <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(fixedStep));
        }
    }

    /// <summary>
    /// Shifts this emitter's world-space position, active particle positions, and floor collision plane
    /// when the local world origin changes. Velocities and local-space particles are unchanged.
    /// </summary>
    /// <param name="localShiftDelta">Translation to apply to local world-space positions.</param>
    /// <param name="newOrigin">Updated global world origin.</param>
    public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
    {
        if (!Descriptor.WorldSpace)
        {
            return;
        }

        Position += localShiftDelta;
        FloorY += localShiftDelta.Y;

        for (int i = 0; i < ActiveCount; i++)
        {
            _particles[i].Position += localShiftDelta;
        }
    }

    private void SimulateActiveParticles(float deltaTime, Action<VFXParticleEvent>? onEvent)
    {
        Vector3 gravity = Descriptor.Gravity;
        float drag = MathF.Max(0f, Descriptor.Drag);
        float damping = MathF.Max(0f, 1f - (drag * deltaTime));
        float turbulence = Descriptor.TurbulenceStrength;
        float time = ElapsedTime;
        bool floorCollision = EnableFloorCollision;
        float floorY = FloorY;
        float restitution = Math.Clamp(BounceRestitution, 0f, 1f);
        FloatCurve? sizeCurve = Descriptor.SizeOverLifetime;
        Vector4Curve? colorCurve = Descriptor.ColorOverLifetime;
        VFXKernel? integrator = _plan?.Integrator;
        VFXFrame frame = default;
        if (integrator is not null)
        {
            frame = _plan!.Controls is { } controls ? _owner!.Get(controls) : new VFXFrame { Seed = _seed };
            frame.DeltaTime = deltaTime;
            frame.Time = _owner!.Tick * deltaTime;
            frame.Count = (uint)ActiveCount;
        }

        for (int i = ActiveCount - 1; i >= 0; i--)
        {
            ref VFXParticle p = ref _particles[i];
            if (integrator is null)
            {
                p.Age += deltaTime;
            }

            if (p.Age < p.Lifetime)
            {
                float normalizedAge = p.NormalizedAge;
                if (sizeCurve is not null)
                {
                    p.Size = _baseSizes[i] * sizeCurve.Evaluate(normalizedAge);
                }

                if (colorCurve is not null)
                {
                    p.Color = colorCurve.Evaluate(normalizedAge);
                }

                if (_plan is { Update.Length: > 0 })
                {
                    var context = new VFXModuleContext(_owner!, this, _baseSizes[i], null);
                    foreach (var module in _plan.Update)
                    {
                        module(ref p, in context);
                    }
                }
                if (integrator is not null && p.Alive != 0)
                {
                    integrator.RunSlot(ref p, frame, (uint)i);
                }
            }

            if (p.Age >= p.Lifetime || p.Alive == 0)
            {
                onEvent?.Invoke(new VFXParticleEvent(VFXParticleEventKind.Death, p.Position, p.Velocity));

                int last = ActiveCount - 1;
                if (i < last)
                {
                    _particles[i] = _particles[last];
                    _baseSizes[i] = _baseSizes[last];
                }

                _particles[last] = default;
                ActiveCount = last;
                continue;
            }

            if (integrator is null)
            {
                p.Velocity += gravity * deltaTime;

                if (turbulence > 0f)
                {
                    float px = (p.Position.X * 1.7f) + time;
                    float py = (p.Position.Y * 1.7f) + (time * 1.13f);
                    float pz = (p.Position.Z * 1.7f) + (time * 0.87f);
                    Vector3 curl = new(
                        (MathF.Sin(py) * MathF.Cos(pz)) - (MathF.Cos(py) * MathF.Sin(pz)),
                        (MathF.Sin(pz) * MathF.Cos(px)) - (MathF.Cos(pz) * MathF.Sin(px)),
                        (MathF.Sin(px) * MathF.Cos(py)) - (MathF.Cos(px) * MathF.Sin(py)));
                    p.Velocity += curl * (turbulence * deltaTime);
                }

                if (drag > 0f)
                {
                    p.Velocity *= damping;
                }

                p.Position += p.Velocity * deltaTime;
                p.Rotation += p.AngularVelocity * deltaTime;
            }

            if (floorCollision && p.Position.Y < floorY)
            {
                p.Position.Y = floorY;
                if (p.Velocity.Y < 0f)
                {
                    p.Velocity.Y = -p.Velocity.Y * restitution;
                    onEvent?.Invoke(new VFXParticleEvent(VFXParticleEventKind.Collision, p.Position, p.Velocity));
                }
            }
        }
    }

    private void EmitForStep(float deltaTime, Action<VFXParticleEvent>? onEvent, float emissionRateScale)
    {
        float duration = Descriptor.Duration;
        float prevTime = ElapsedTime;
        float nextTime = prevTime + deltaTime;
        float emitDt = deltaTime;

        if (duration > 0f)
        {
            if (Descriptor.Looping)
            {
                while (nextTime >= duration)
                {
                    TriggerBurstsUpTo(duration, onEvent);
                    nextTime -= duration;
                    Array.Clear(_burstCyclesEmitted, 0, _burstCyclesEmitted.Length);
                }
            }
            else
            {
                if (prevTime >= duration)
                {
                    ElapsedTime = duration;
                    return;
                }

                if (nextTime > duration)
                {
                    emitDt = duration - prevTime;
                    nextTime = duration;
                }
            }
        }

        ElapsedTime = nextTime;

        float rate = _plan?.Rate is { } parameter ? _owner!.Get(parameter) : Descriptor.EmissionRate;
        rate *= emissionRateScale;
        if (float.IsFinite(rate) && rate > 0f && emitDt > 0f)
        {
            _emissionAccumulator += rate * emitDt;
            int toEmit = int.CreateSaturating(_emissionAccumulator);
            if (toEmit > 0)
            {
                _emissionAccumulator = toEmit == int.MaxValue ? 0f : _emissionAccumulator - toEmit;
                EmitCore(toEmit, onEvent);
            }
        }

        TriggerBurstsUpTo(ElapsedTime, onEvent);
    }

    private void TriggerBurstsUpTo(float currentTime, Action<VFXParticleEvent>? onEvent)
    {
        VFXBurst[] bursts = Descriptor.Bursts;
        int burstCount = Math.Min(bursts.Length, _burstCyclesEmitted.Length);
        for (int b = 0; b < burstCount; b++)
        {
            VFXBurst burst = bursts[b];
            int maxCycles = Math.Max(1, burst.Cycles);
            float interval = MathF.Max(0f, burst.Interval);
            int first = _burstCyclesEmitted[b];
            int end = maxCycles;
            // Find all due cycles at once so a large burst cannot defeat a small spawn budget.
            while (first < end)
            {
                int mid = first + ((end - first) / 2);
                float triggerTime = burst.Time + (mid * interval);
                if (currentTime + 1e-6f >= triggerTime)
                {
                    first = mid + 1;
                }
                else
                {
                    end = mid;
                }
            }

            int due = first - _burstCyclesEmitted[b];
            _burstCyclesEmitted[b] = first;
            EmitCore((long)due * burst.Count, onEvent);
        }
    }

    private void SpawnParticle(Action<VFXParticleEvent>? onEvent, VFXParticleEvent? source, float inheritVelocity)
    {
        if (ActiveCount >= _particles.Length)
        {
            return;
        }

        SampleShape(out Vector3 localOffset, out Vector3 localDirection);

        Vector3 spawnPosition = Descriptor.WorldSpace
            ? (source?.Position ?? Position) + Vector3.Transform(localOffset, Rotation)
            : localOffset;
        Vector3 spawnDirection = Descriptor.WorldSpace
            ? Vector3.Transform(localDirection, Rotation)
            : localDirection;

        float speed = NextRange(Descriptor.MinSpeed, Descriptor.MaxSpeed);
        float lifetime = MathF.Max(1e-4f, NextRange(Descriptor.MinLifetime, Descriptor.MaxLifetime));
        float baseSize = MathF.Max(0f, NextRange(Descriptor.MinSize, Descriptor.MaxSize));

        float initialSize = Descriptor.SizeOverLifetime is not null
            ? baseSize * Descriptor.SizeOverLifetime.Evaluate(0f)
            : baseSize;
        Vector4 initialColor = Descriptor.ColorOverLifetime is not null
            ? Descriptor.ColorOverLifetime.Evaluate(0f)
            : Descriptor.InitialColor;

        int index = ActiveCount++;
        _baseSizes[index] = baseSize;
        _particles[index] = new VFXParticle
        {
            Position = spawnPosition,
            Age = 0f,
            Velocity = (spawnDirection * speed) + ((source?.Velocity ?? Vector3.Zero) * inheritVelocity),
            Lifetime = lifetime,
            Color = initialColor,
            Size = initialSize,
            Rotation = 0f,
            AngularVelocity = 0f,
            Alive = 1u,
        };

        ref VFXParticle particle = ref _particles[index];
        if (_plan is { Spawn.Length: > 0 })
        {
            var context = new VFXModuleContext(_owner!, this, baseSize, source);
            foreach (var module in _plan.Spawn)
            {
                module(ref particle, in context);
            }

            if (particle.Alive == 0)
            {
                ActiveCount--;
                return;
            }
        }

        onEvent?.Invoke(new VFXParticleEvent(VFXParticleEventKind.Spawn, particle.Position, particle.Velocity));
    }

    private void SampleShape(out Vector3 offset, out Vector3 direction)
    {
        Vector3 extents = Descriptor.ShapeExtents;
        switch (Descriptor.Shape)
        {
            case VFXEmitterShape.Sphere:
            {
                Vector3 dir = NextUnitVector();
                float radius = MathF.Cbrt(NextFloat());
                offset = new Vector3(
                    dir.X * radius * extents.X,
                    dir.Y * radius * extents.Y,
                    dir.Z * radius * extents.Z);
                direction = dir;
                break;
            }

            case VFXEmitterShape.Cone:
            {
                float angle = Math.Clamp(Descriptor.ConeAngleRadians, 0f, MathF.PI);
                float cosAngle = MathF.Cos(angle);
                float cosTheta = 1f - (NextFloat() * (1f - cosAngle));
                float sinTheta = MathF.Sqrt(MathF.Max(0f, 1f - (cosTheta * cosTheta)));
                float phi = NextFloat() * MathF.Tau;
                offset = Vector3.Zero;
                direction = new Vector3(sinTheta * MathF.Cos(phi), cosTheta, sinTheta * MathF.Sin(phi));
                break;
            }

            case VFXEmitterShape.Box:
            {
                offset = new Vector3(
                    NextRange(-extents.X, extents.X),
                    NextRange(-extents.Y, extents.Y),
                    NextRange(-extents.Z, extents.Z));
                direction = NextUnitVector();
                break;
            }

            default:
            {
                offset = Vector3.Zero;
                direction = NextUnitVector();
                break;
            }
        }
    }

    private Vector3 NextUnitVector()
    {
        float z = (NextFloat() * 2f) - 1f;
        float phi = NextFloat() * MathF.Tau;
        float r = MathF.Sqrt(MathF.Max(0f, 1f - (z * z)));
        return new Vector3(r * MathF.Cos(phi), z, r * MathF.Sin(phi));
    }

    private float NextRange(float min, float max)
    {
        if (max <= min)
        {
            return min;
        }

        return min + ((max - min) * NextFloat());
    }

    internal float NextFloat()
    {
        uint x = _rngState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _rngState = x;
        return (x & 0x00FFFFFFu) * (1f / 16777216f);
    }
}
