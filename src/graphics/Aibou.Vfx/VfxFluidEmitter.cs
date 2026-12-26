using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Aibou.Vfx;

/// <summary>
/// Describes a continuous emitter or one-shot impulse injected into a visual GPU fluid.
/// Coordinates and radius are normalized to <c>[0, 1]</c> across the grid domain.
/// </summary>
public readonly struct VfxFluidEmitter
{
    /// <summary>Normalized domain center in <c>[0, 1]^3</c> (+Y up).</summary>
    public Vector3 Position { get; init; }

    /// <summary>Normalized splat radius relative to the grid width.</summary>
    public float Radius { get; init; }

    /// <summary>Velocity impulse in grid cells per second (ignored for <see cref="VfxFluidKind.Ripples"/>).</summary>
    public Vector3 Velocity { get; init; }

    /// <summary>
    /// Field quantity injected per second (or per impulse):
    /// smoke <c>(r, g, b, temperature)</c>, ink <c>(r, g, b, density)</c>,
    /// fire <c>(fuel, temperature, smoke, ember)</c>, or ripples <c>(height, 0, 0, 0)</c>.
    /// </summary>
    public Vector4 Value { get; init; }

    /// <summary>Injection strength multiplier.</summary>
    public float Strength { get; init; }

    /// <summary>Creates a rising smoke nozzle emitter.</summary>
    public static VfxFluidEmitter SmokeNozzle(
        Vector3 position,
        float radius,
        Vector3 velocity,
        Vector3 tint,
        float temperature = 1.2f,
        float strength = 1f) => new()
    {
        Position = position,
        Radius = radius,
        Velocity = velocity,
        Value = new Vector4(tint, temperature),
        Strength = strength
    };

    /// <summary>Creates a colored ink jet emitter.</summary>
    public static VfxFluidEmitter InkJet(
        Vector3 position,
        float radius,
        Vector3 velocity,
        Vector3 color,
        float density = 1f,
        float strength = 1f) => new()
    {
        Position = position,
        Radius = radius,
        Velocity = velocity,
        Value = new Vector4(color, density),
        Strength = strength
    };

    /// <summary>Creates a combusting fire burner emitter.</summary>
    [SuppressMessage("Design", "CA1030:Use events where appropriate", Justification = "Factory method for visual fire fluid burner emitter, not an event trigger.")]
    public static VfxFluidEmitter FireBurner(
        Vector3 position,
        float radius,
        Vector3 velocity,
        float fuel = 1.0f,
        float temperature = 1.6f,
        float smoke = 0.25f,
        float strength = 1f) => new()
    {
        Position = position,
        Radius = radius,
        Velocity = velocity,
        Value = new Vector4(fuel, temperature, smoke, temperature * 0.5f),
        Strength = strength
    };

    /// <summary>Creates a 2D surface ripple droplet impulse.</summary>
    public static VfxFluidEmitter RippleDrop(
        Vector2 position,
        float radius,
        float amplitude = 1f) => new()
    {
        Position = new Vector3(position, 0.5f),
        Radius = radius,
        Velocity = Vector3.Zero,
        Value = new Vector4(amplitude, 0f, 0f, 0f),
        Strength = 1f
    };
}
