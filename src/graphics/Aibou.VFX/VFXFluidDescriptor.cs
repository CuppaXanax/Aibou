using System.Numerics;

namespace Aibou.VFX;

/// <summary>Immutable visual fluid simulation descriptor authored with <see cref="VFXFluidBuilder"/>.</summary>
public sealed class VFXFluidDescriptor
{
    private readonly VFXFluidEmitter[] _emitters;

    internal VFXFluidDescriptor(
        VFXFluidKind kind,
        int width,
        int height,
        int depth,
        VFXFluidBoundary boundary,
        float fixedDeltaTime,
        float velocityDissipation,
        float fieldDissipation,
        float temperatureDissipation,
        float buoyancy,
        float gravity,
        float vorticity,
        Vector3 wind,
        int pressureIterations,
        float waveSpeed,
        float waveDamping,
        float fuelBurnRate,
        float ignitionTemperature,
        float smokeYield,
        float coolingRate,
        VFXFluidEmitter[] emitters)
    {
        Kind = kind;
        Width = width;
        Height = height;
        Depth = depth;
        Boundary = boundary;
        FixedDeltaTime = fixedDeltaTime;
        VelocityDissipation = velocityDissipation;
        FieldDissipation = fieldDissipation;
        TemperatureDissipation = temperatureDissipation;
        Buoyancy = buoyancy;
        Gravity = gravity;
        Vorticity = vorticity;
        Wind = wind;
        PressureIterations = pressureIterations;
        WaveSpeed = waveSpeed;
        WaveDamping = waveDamping;
        FuelBurnRate = fuelBurnRate;
        IgnitionTemperature = ignitionTemperature;
        SmokeYield = smokeYield;
        CoolingRate = coolingRate;
        _emitters = emitters;
    }

    /// <summary>Visual fluid simulation model.</summary>
    public VFXFluidKind Kind { get; }
    /// <summary>Grid width in cells (X, fastest axis).</summary>
    public int Width { get; }
    /// <summary>Grid height in cells (Y).</summary>
    public int Height { get; }
    /// <summary>Grid depth in cells (Z; 1 for 2D fluids and ripples).</summary>
    public int Depth { get; }
    /// <summary>Boundary condition along grid walls.</summary>
    public VFXFluidBoundary Boundary { get; }
    /// <summary>Default simulation time step in seconds.</summary>
    public float FixedDeltaTime { get; }
    /// <summary>Velocity damping rate per second.</summary>
    public float VelocityDissipation { get; }
    /// <summary>Visual density/dye/smoke damping rate per second.</summary>
    public float FieldDissipation { get; }
    /// <summary>Thermal damping rate per second for smoke and fire.</summary>
    public float TemperatureDissipation { get; }
    /// <summary>Upward thermal buoyancy acceleration scale.</summary>
    public float Buoyancy { get; }
    /// <summary>Downward density settling scale.</summary>
    public float Gravity { get; }
    /// <summary>Vorticity confinement curl amplification strength.</summary>
    public float Vorticity { get; }
    /// <summary>Ambient directional wind acceleration in cells per second squared.</summary>
    public Vector3 Wind { get; }
    /// <summary>Jacobi pressure projection iterations per step (0 for ripples).</summary>
    public int PressureIterations { get; }
    /// <summary>Ripple wave propagation speed in grid cells per second.</summary>
    public float WaveSpeed { get; }
    /// <summary>Per-step multiplicative wave damping in <c>(0, 1]</c>.</summary>
    public float WaveDamping { get; }
    /// <summary>Fire fuel combustion rate per second.</summary>
    public float FuelBurnRate { get; }
    /// <summary>Minimum temperature required for fire fuel ignition.</summary>
    public float IgnitionTemperature { get; }
    /// <summary>Smoke generated per unit of burned fuel.</summary>
    public float SmokeYield { get; }
    /// <summary>Radiative cooling coefficient for fire temperature.</summary>
    public float CoolingRate { get; }
    /// <summary>Authored continuous emitters applied on every step.</summary>
    public ReadOnlySpan<VFXFluidEmitter> Emitters => _emitters;
    /// <summary>Total number of cells (<c>Width * Height * Depth</c>).</summary>
    public int CellCount => Width * Height * Depth;
}
