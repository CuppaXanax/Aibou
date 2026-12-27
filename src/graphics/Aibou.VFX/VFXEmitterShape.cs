namespace Aibou.VFX;

/// <summary>
/// Defines the geometric volume from which a <see cref="ParticleEmitter"/> spawns particles.
/// </summary>
public enum VFXEmitterShape
{
    /// <summary>Spawns particles from a single origin point.</summary>
    Point = 0,

    /// <summary>Spawns particles within a sphere or ellipsoid scaled by emitter extents.</summary>
    Sphere = 1,

    /// <summary>Spawns particles directed inside a cone around the emitter up axis.</summary>
    Cone = 2,

    /// <summary>Spawns particles within an axis-aligned box defined by half-extents.</summary>
    Box = 3,
}
