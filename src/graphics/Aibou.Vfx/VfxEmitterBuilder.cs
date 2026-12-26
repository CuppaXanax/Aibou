using System.Numerics;
using Aibou.Animation.Curves;

namespace Aibou.Vfx;

/// <summary>Authors a particle stack. New stacks emit only on demand until given a rate or burst.</summary>
public sealed class VfxEmitterBuilder
{
    private readonly VfxEmitterDescriptor _descriptor = new() { EmissionRate = 0, Gravity = Vector3.Zero };
    private readonly List<VfxParticleModule> _spawn = [];
    private readonly List<VfxParticleModule> _update = [];
    private readonly List<(string Target, EventRoute Route)> _routes = [];
    private readonly object _layout;
    private VfxParameter<float>? _rate;
    private VfxKernel? _integrator;
    private VfxParameter<VfxFrame>? _controls;
    private float? _floor;
    private float _restitution;

    internal VfxEmitterBuilder(string name, object layout)
    {
        _descriptor.Name = name;
        _layout = layout;
    }

    /// <summary>Sets the preallocated particle pool size.</summary>
    public VfxEmitterBuilder Capacity(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        _descriptor.MaxParticles = count;
        return this;
    }

    /// <summary>Sets the continuous spawn rate in particles per second.</summary>
    public VfxEmitterBuilder Rate(float particlesPerSecond)
    {
        CheckRange(particlesPerSecond, particlesPerSecond);
        _rate = null;
        _descriptor.EmissionRate = particlesPerSecond;
        return this;
    }

    /// <summary>Binds the emission rate to a live parameter. Nonpositive and nonfinite values pause continuous emission.</summary>
    public VfxEmitterBuilder Rate(VfxParameter<float> particlesPerSecond)
    {
        ValidateParameter(particlesPerSecond);
        _rate = particlesPerSecond;
        return this;
    }

    /// <summary>Adds a scheduled burst at the given cycle time in seconds.</summary>
    public VfxEmitterBuilder Burst(int count, float time = 0f, int cycles = 1, float interval = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cycles);
        CheckRange(time, time);
        CheckRange(interval, interval);
        _descriptor.Bursts = [.. _descriptor.Bursts, new VfxBurst(time, count, cycles, interval)];
        return this;
    }

    /// <summary>Sets cycle length in seconds and whether scheduled emissions repeat.</summary>
    public VfxEmitterBuilder Duration(float seconds, bool looping = false)
    {
        CheckRange(seconds, seconds);
        ArgumentOutOfRangeException.ThrowIfZero(seconds);
        _descriptor.Duration = seconds;
        _descriptor.Looping = looping;
        return this;
    }

    /// <summary>Sets spawn geometry, scale and cone half-angle (radians).</summary>
    public VfxEmitterBuilder Shape(VfxEmitterShape shape, Vector3 extents, float coneAngle = MathF.PI / 6f)
    {
        if (!Enum.IsDefined(shape))
        {
            throw new ArgumentOutOfRangeException(nameof(shape));
        }

        CheckRange(extents.X, extents.X);
        CheckRange(extents.Y, extents.Y);
        CheckRange(extents.Z, extents.Z);
        CheckRange(coneAngle, MathF.PI);
        _descriptor.Shape = shape;
        _descriptor.ShapeExtents = extents;
        _descriptor.ConeAngleRadians = coneAngle;
        return this;
    }

    /// <summary>Sets the launch speed range.</summary>
    public VfxEmitterBuilder Speed(float minimum, float maximum)
    {
        CheckRange(minimum, maximum);
        _descriptor.MinSpeed = minimum;
        _descriptor.MaxSpeed = maximum;
        return this;
    }

    /// <summary>Sets the lifetime range in seconds.</summary>
    public VfxEmitterBuilder Lifetime(float minimum, float maximum)
    {
        CheckRange(minimum, maximum);
        ArgumentOutOfRangeException.ThrowIfZero(minimum);
        _descriptor.MinLifetime = minimum;
        _descriptor.MaxLifetime = maximum;
        return this;
    }

    /// <summary>Sets the base size range and optional multiplier curve over normalized age.</summary>
    public VfxEmitterBuilder Size(float minimum, float maximum, FloatCurve? overLifetime = null)
    {
        CheckRange(minimum, maximum);
        _descriptor.MinSize = minimum;
        _descriptor.MaxSize = maximum;
        _descriptor.SizeOverLifetime = overLifetime;
        return this;
    }

    /// <summary>Sets a constant initial color.</summary>
    public VfxEmitterBuilder Color(Vector4 color)
    {
        _descriptor.InitialColor = color;
        _descriptor.ColorOverLifetime = null;
        return this;
    }

    /// <summary>Sets the color curve over normalized age.</summary>
    public VfxEmitterBuilder Color(Vector4Curve overLifetime)
    {
        ArgumentNullException.ThrowIfNull(overLifetime);
        _descriptor.ColorOverLifetime = overLifetime;
        return this;
    }

    /// <summary>Enables floor collision and bounce events.</summary>
    public VfxEmitterBuilder Floor(float height, float restitution = 0.5f)
    {
        if (!float.IsFinite(height))
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        CheckRange(restitution, 1f);
        _floor = height;
        _restitution = restitution;
        return this;
    }

    /// <summary>Appends a module after particle initialization and before the spawn event.</summary>
    public VfxEmitterBuilder Spawn(VfxParticleModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _spawn.Add(module);
        return this;
    }

    /// <summary>Replaces built-in aging and motion with the CPU version of an attributed integration kernel.</summary>
    public VfxEmitterBuilder Integrate(VfxKernel kernel, VfxParameter<VfxFrame>? controls = null)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        if (controls is not null)
        {
            ValidateParameter(controls);
        }
        _integrator = kernel;
        _controls = controls;
        return this;
    }

    /// <summary>Appends a module after sampling curves, before motion and collision.</summary>
    public VfxEmitterBuilder Update(VfxParticleModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _update.Add(module);
        return this;
    }

    /// <summary>Appends a constant acceleration to the update stack.</summary>
    public VfxEmitterBuilder Accelerate(Vector3 acceleration) =>
        Update((ref VfxParticle p, in VfxModuleContext c) => p.Velocity += acceleration * c.DeltaTime);

    /// <summary>Samples an instance's spatial acceleration field at each particle.</summary>
    public VfxEmitterBuilder Accelerate<T>(VfxData<T> field) where T : class, IVfxField<Vector3>
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Layout != _layout)
        {
            throw new ArgumentException("Field belongs to a different builder.", nameof(field));
        }
        return Update((ref VfxParticle p, in VfxModuleContext c) =>
            p.Velocity += c.Get(field).Sample(p.Position, c.Tick * c.DeltaTime) * c.DeltaTime);
    }

    /// <summary>Appends acceleration controlled by a live vector parameter.</summary>
    public VfxEmitterBuilder Accelerate(VfxParameter<Vector3> acceleration)
    {
        ValidateParameter(acceleration);
        return Update((ref VfxParticle p, in VfxModuleContext c) => p.Velocity += c.Get(acceleration) * c.DeltaTime);
    }

    /// <summary>Appends linear drag clamped to prevent velocity reversal.</summary>
    public VfxEmitterBuilder Drag(float coefficient)
    {
        CheckRange(coefficient, coefficient);
        return Update((ref VfxParticle p, in VfxModuleContext c) =>
            p.Velocity *= MathF.Max(0f, 1f - (coefficient * c.DeltaTime)));
    }

    /// <summary>Emits particles at an event position, optionally adding a fraction of the source velocity.</summary>
    public VfxEmitterBuilder On(VfxParticleEventKind kind, string target, int count = 1, float inheritVelocity = 0f)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        if (!float.IsFinite(inheritVelocity))
        {
            throw new ArgumentOutOfRangeException(nameof(inheritVelocity));
        }

        _routes.Add((target, new EventRoute(kind, 0, count, inheritVelocity)));
        return this;
    }

    internal EmitterPlan Compile(Dictionary<string, int> indices, float step)
    {
        if (_descriptor.Looping && _descriptor.Duration < step)
        {
            throw new InvalidOperationException("Looping emitters require at least one fixed step per cycle.");
        }

        var routes = new EventRoute[_routes.Count];
        for (int i = 0; i < routes.Length; i++)
        {
            var (target, route) = _routes[i];
            if (!indices.TryGetValue(target, out int index))
            {
                throw new InvalidOperationException($"Unknown subemitter '{target}'.");
            }

            routes[i] = route with { Target = index };
        }

        return new EmitterPlan(_descriptor.Snapshot(), [.. _spawn], [.. _update], routes, _floor, _restitution, _rate,
            _integrator, _controls);
    }

    private void ValidateParameter<T>(VfxParameter<T> parameter) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(parameter);
        if (parameter.Layout != _layout)
        {
            throw new ArgumentException("Parameter belongs to a different builder.", nameof(parameter));
        }
    }

    private static void CheckRange(float minimum, float maximum)
    {
        if (!float.IsFinite(minimum) || minimum < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(minimum));
        }

        if (!float.IsFinite(maximum) || maximum < minimum)
        {
            throw new ArgumentOutOfRangeException(nameof(maximum));
        }
    }
}
