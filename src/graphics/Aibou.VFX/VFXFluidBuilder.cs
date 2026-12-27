using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Aibou.VFX;

/// <summary>
/// Fluent C# builder for purely visual GPU fluids (smoke, ink, fire, and ripples).
/// Produces an immutable <see cref="VFXFluidDescriptor"/> without gameplay physics coupling.
/// </summary>
public sealed class VFXFluidBuilder
{
    private readonly VFXFluidKind _kind;
    private readonly List<VFXFluidEmitter> _emitters = [];
    private int _width;
    private int _height;
    private int _depth;
    private VFXFluidBoundary _boundary;
    private float _fixedDeltaTime = 1f / 60f;
    private float _velocityDissipation;
    private float _fieldDissipation;
    private float _temperatureDissipation;
    private float _buoyancy;
    private float _gravity;
    private float _vorticity;
    private Vector3 _wind;
    private int _pressureIterations;
    private float _waveSpeed;
    private float _waveDamping;
    private float _fuelBurnRate;
    private float _ignitionTemperature;
    private float _smokeYield;
    private float _coolingRate;

    private VFXFluidBuilder(VFXFluidKind kind, int width, int height, int depth)
    {
        _kind = kind;
        Size(width, height, depth);
    }

    /// <summary>Starts a fluent buoyant smoke fluid preset.</summary>
    public static VFXFluidBuilder Smoke(int width = 128, int height = 128, int depth = 1) =>
        new VFXFluidBuilder(VFXFluidKind.Smoke, width, height, depth)
            .Boundary(VFXFluidBoundary.OpenTop)
            .Dissipation(velocity: 0.25f, field: 0.35f, temperature: 0.55f)
            .Buoyancy(thermalLift: 18f, gravity: 1.5f)
            .Vorticity(1.8f)
            .PressureIterations(20);

    /// <summary>Starts a fluent swirling ink dye preset.</summary>
    public static VFXFluidBuilder Ink(int width = 128, int height = 128, int depth = 1) =>
        new VFXFluidBuilder(VFXFluidKind.Ink, width, height, depth)
            .Boundary(VFXFluidBoundary.Closed)
            .Dissipation(velocity: 0.15f, field: 0.08f, temperature: 0.5f)
            .Buoyancy(thermalLift: 0f, gravity: 0f)
            .Vorticity(2.4f)
            .PressureIterations(24);

    /// <summary>Starts a fluent combusting fire and rising smoke preset.</summary>
    [SuppressMessage("Design", "CA1030:Use events where appropriate", Justification = "Fluent preset factory for visual fire fluid simulation, not an event trigger.")]
    public static VFXFluidBuilder Fire(int width = 128, int height = 128, int depth = 1) =>
        new VFXFluidBuilder(VFXFluidKind.Fire, width, height, depth)
            .Boundary(VFXFluidBoundary.OpenTop)
            .Dissipation(velocity: 0.2f, field: 0.65f, temperature: 1.1f)
            .Buoyancy(thermalLift: 32f, gravity: 1.2f)
            .Vorticity(2.6f)
            .PressureIterations(20)
            .Combustion(burnRate: 2.2f, ignitionTemperature: 0.2f, smokeYield: 0.7f, coolingRate: 1.4f);

    /// <summary>Starts a fluent 2D damped surface ripples preset.</summary>
    public static VFXFluidBuilder Ripples(int width = 128, int height = 128) =>
        new VFXFluidBuilder(VFXFluidKind.Ripples, width, height, 1)
            .Boundary(VFXFluidBoundary.Closed)
            .Wave(speed: 28f, damping: 0.985f)
            .PressureIterations(0);

    /// <summary>Sets the grid resolution. Ripples require <paramref name="depth"/> equal to 1.</summary>
    public VFXFluidBuilder Size(int width, int height, int depth = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 4);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        if (_kind == VFXFluidKind.Ripples && depth != 1)
        {
            throw new ArgumentOutOfRangeException(nameof(depth), "Ripples are 2D and require depth == 1.");
        }
        _ = checked(width * height * depth);
        _width = width;
        _height = height;
        _depth = depth;
        return this;
    }

    /// <summary>Selects boundary conditions along grid edges.</summary>
    public VFXFluidBuilder Boundary(VFXFluidBoundary boundary)
    {
        if (!Enum.IsDefined(boundary))
        {
            throw new ArgumentOutOfRangeException(nameof(boundary));
        }
        _boundary = boundary;
        return this;
    }

    /// <summary>Sets the default simulation step duration in seconds.</summary>
    public VFXFluidBuilder FixedStep(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds <= 0f || seconds > 0.25f)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "Fixed step must be finite in (0, 0.25].");
        }
        _fixedDeltaTime = seconds;
        return this;
    }

    /// <summary>Sets per-second damping rates for velocity, visual field density, and temperature.</summary>
    public VFXFluidBuilder Dissipation(float velocity, float field, float temperature = 0.5f)
    {
        ValidateNonNegative(velocity, nameof(velocity));
        ValidateNonNegative(field, nameof(field));
        ValidateNonNegative(temperature, nameof(temperature));
        _velocityDissipation = velocity;
        _fieldDissipation = field;
        _temperatureDissipation = temperature;
        return this;
    }

    /// <summary>Sets upward thermal lift and downward density settling.</summary>
    public VFXFluidBuilder Buoyancy(float thermalLift, float gravity = 0f)
    {
        ValidateFinite(thermalLift, nameof(thermalLift));
        ValidateFinite(gravity, nameof(gravity));
        _buoyancy = thermalLift;
        _gravity = gravity;
        return this;
    }

    /// <summary>Sets vorticity confinement curl strength.</summary>
    public VFXFluidBuilder Vorticity(float strength)
    {
        ValidateNonNegative(strength, nameof(strength));
        _vorticity = strength;
        return this;
    }

    /// <summary>Sets ambient directional wind acceleration in cells per second squared.</summary>
    public VFXFluidBuilder Wind(Vector3 acceleration)
    {
        ValidateFinite(acceleration.X, nameof(acceleration));
        ValidateFinite(acceleration.Y, nameof(acceleration));
        ValidateFinite(acceleration.Z, nameof(acceleration));
        _wind = acceleration;
        return this;
    }

    /// <summary>Sets the Jacobi pressure projection iteration count. Only ripples can omit projection.</summary>
    public VFXFluidBuilder PressureIterations(int iterations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, _kind == VFXFluidKind.Ripples ? 0 : 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(iterations, 128);
        _pressureIterations = iterations;
        return this;
    }

    /// <summary>Sets ripple wave propagation speed (cells/sec) and per-step multiplicative damping.</summary>
    public VFXFluidBuilder Wave(float speed, float damping = 0.985f)
    {
        if (!float.IsFinite(speed) || speed <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(speed));
        }
        if (!float.IsFinite(damping) || damping <= 0f || damping > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(damping));
        }
        _waveSpeed = speed;
        _waveDamping = damping;
        return this;
    }

    /// <summary>Configures visual fire combustion, smoke yield, and radiative cooling.</summary>
    public VFXFluidBuilder Combustion(
        float burnRate,
        float ignitionTemperature = 0.2f,
        float smokeYield = 0.7f,
        float coolingRate = 1.4f)
    {
        ValidateNonNegative(burnRate, nameof(burnRate));
        ValidateNonNegative(ignitionTemperature, nameof(ignitionTemperature));
        ValidateNonNegative(smokeYield, nameof(smokeYield));
        ValidateNonNegative(coolingRate, nameof(coolingRate));
        _fuelBurnRate = burnRate;
        _ignitionTemperature = ignitionTemperature;
        _smokeYield = smokeYield;
        _coolingRate = coolingRate;
        return this;
    }

    /// <summary>Appends a continuous emitter evaluated on each simulation step.</summary>
    public VFXFluidBuilder Emit(VFXFluidEmitter emitter)
    {
        ValidateEmitter(emitter);
        _emitters.Add(emitter);
        return this;
    }

    /// <summary>Appends a continuous nozzle emitter with normalized position, radius, velocity, and field value.</summary>
    public VFXFluidBuilder Nozzle(
        Vector3 normalizedPosition,
        float radius,
        Vector3 velocity,
        Vector4 value,
        float strength = 1f) =>
        Emit(new VFXFluidEmitter
        {
            Position = normalizedPosition,
            Radius = radius,
            Velocity = velocity,
            Value = value,
            Strength = strength
        });

    /// <summary>Appends a continuous ripple droplet emitter at a normalized 2D location.</summary>
    public VFXFluidBuilder Drop(Vector2 normalizedPosition, float radius, float amplitude = 1f) =>
        Emit(VFXFluidEmitter.RippleDrop(normalizedPosition, radius, amplitude));

    /// <summary>Snapshots the current configuration into an immutable <see cref="VFXFluidDescriptor"/>.</summary>
    public VFXFluidDescriptor Build() => new(
        _kind,
        _width,
        _height,
        _depth,
        _boundary,
        _fixedDeltaTime,
        _velocityDissipation,
        _fieldDissipation,
        _temperatureDissipation,
        _buoyancy,
        _gravity,
        _vorticity,
        _wind,
        _pressureIterations,
        _waveSpeed,
        _waveDamping,
        _fuelBurnRate,
        _ignitionTemperature,
        _smokeYield,
        _coolingRate,
        _emitters.ToArray());

    internal static void ValidateEmitter(in VFXFluidEmitter emitter)
    {
        ValidateFinite(emitter.Position.X, nameof(emitter));
        ValidateFinite(emitter.Position.Y, nameof(emitter));
        ValidateFinite(emitter.Position.Z, nameof(emitter));
        if (!float.IsFinite(emitter.Radius) || emitter.Radius <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(emitter), "Emitter radius must be finite and positive.");
        }
        ValidateFinite(emitter.Velocity.X, nameof(emitter));
        ValidateFinite(emitter.Velocity.Y, nameof(emitter));
        ValidateFinite(emitter.Velocity.Z, nameof(emitter));
        ValidateFinite(emitter.Value.X, nameof(emitter));
        ValidateFinite(emitter.Value.Y, nameof(emitter));
        ValidateFinite(emitter.Value.Z, nameof(emitter));
        ValidateFinite(emitter.Value.W, nameof(emitter));
        ValidateFinite(emitter.Strength, nameof(emitter));
    }

    private static void ValidateFinite(float value, string paramName)
    {
        if (!float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName);
        }
    }

    private static void ValidateNonNegative(float value, string paramName)
    {
        if (!float.IsFinite(value) || value < 0f)
        {
            throw new ArgumentOutOfRangeException(paramName);
        }
    }
}
