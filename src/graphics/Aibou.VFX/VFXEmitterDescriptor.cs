using System.Numerics;
using Aibou.Animation.Curves;

namespace Aibou.VFX;

/// <summary>
/// Configuration descriptor defining emission rates, spawn geometry, kinematics,
/// lifetime curves, and burst schedules for a <see cref="ParticleEmitter"/>.
/// </summary>
public sealed class VFXEmitterDescriptor
{
    internal VFXEmitterDescriptor Snapshot()
    {
        var copy = (VFXEmitterDescriptor)MemberwiseClone();
        copy.Bursts = (VFXBurst[])Bursts.Clone();
        if (SizeOverLifetime is { } size)
        {
            copy.SizeOverLifetime = new FloatCurve(size.Keys, size.PreWrap, size.PostWrap);
        }

        if (ColorOverLifetime is { } color)
        {
            copy.ColorOverLifetime = new Vector4Curve(color.Keys, color.PreWrap, color.PostWrap);
        }

        return copy;
    }

    /// <summary>Gets or sets the logical name of the emitter.</summary>
    public string Name { get; set; } = "Emitter";

    /// <summary>Gets or sets the maximum number of simultaneously active particles preallocated in the emitter pool.</summary>
    public int MaxParticles { get; set; } = 1024;

    /// <summary>Gets or sets the continuous emission rate in particles per second.</summary>
    public float EmissionRate { get; set; } = 32f;

    /// <summary>Gets or sets the spawn volume shape.</summary>
    public VFXEmitterShape Shape { get; set; } = VFXEmitterShape.Point;

    /// <summary>Gets or sets the shape extents (radius/scale for spheres, half-extents for boxes).</summary>
    public Vector3 ShapeExtents { get; set; } = Vector3.One;

    /// <summary>Gets or sets the half-angle in radians for <see cref="VFXEmitterShape.Cone"/> emitters.</summary>
    public float ConeAngleRadians { get; set; } = MathF.PI / 6f;

    /// <summary>Gets or sets the minimum initial launch speed in units per second.</summary>
    public float MinSpeed { get; set; } = 1f;

    /// <summary>Gets or sets the maximum initial launch speed in units per second.</summary>
    public float MaxSpeed { get; set; } = 3f;

    /// <summary>Gets or sets the minimum particle lifetime in seconds.</summary>
    public float MinLifetime { get; set; } = 0.5f;

    /// <summary>Gets or sets the maximum particle lifetime in seconds.</summary>
    public float MaxLifetime { get; set; } = 1.5f;

    /// <summary>Gets or sets the minimum initial particle size.</summary>
    public float MinSize { get; set; } = 0.1f;

    /// <summary>Gets or sets the maximum initial particle size.</summary>
    public float MaxSize { get; set; } = 0.25f;

    /// <summary>Gets or sets the default RGBA color assigned when <see cref="ColorOverLifetime"/> is <see langword="null"/>.</summary>
    public Vector4 InitialColor { get; set; } = Vector4.One;

    /// <summary>Gets or sets the constant gravity acceleration vector in units per second squared.</summary>
    public Vector3 Gravity { get; set; } = new(0f, -9.81f, 0f);

    /// <summary>Gets or sets the linear velocity drag coefficient.</summary>
    public float Drag { get; set; }

    /// <summary>Gets or sets the sinusoidal curl-like turbulence acceleration strength.</summary>
    public float TurbulenceStrength { get; set; }

    /// <summary>Gets or sets a value indicating whether spawned particles are simulated in world space.</summary>
    public bool WorldSpace { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the emitter loops after <see cref="Duration"/> elapses.</summary>
    public bool Looping { get; set; } = true;

    /// <summary>Gets or sets the emitter cycle duration in seconds.</summary>
    public float Duration { get; set; } = 5f;

    /// <summary>Gets or sets an optional curve multiplying each particle's base size over normalized lifetime <c>[0, 1]</c>.</summary>
    public FloatCurve? SizeOverLifetime { get; set; }

    /// <summary>Gets or sets an optional curve evaluating each particle's RGBA color over normalized lifetime <c>[0, 1]</c>.</summary>
    public Vector4Curve? ColorOverLifetime { get; set; }

    /// <summary>Gets or sets the scheduled emission bursts.</summary>
    public VFXBurst[] Bursts { get; set; } = [];
}
