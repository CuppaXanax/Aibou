using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.VFX;

/// <summary>
/// Blittable 64-byte GPU-aligned simulation state for a single particle.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 64)]
public struct VFXParticle
{
    /// <summary>Current particle position in simulation space.</summary>
    public Vector3 Position;

    /// <summary>Elapsed lifetime of the particle in seconds.</summary>
    public float Age;

    /// <summary>Current particle linear velocity in units per second.</summary>
    public Vector3 Velocity;

    /// <summary>Total lifetime of the particle in seconds before expiry.</summary>
    public float Lifetime;

    /// <summary>Current RGBA particle color.</summary>
    public Vector4 Color;

    /// <summary>Current particle uniform size.</summary>
    public float Size;

    /// <summary>Current particle roll rotation in radians.</summary>
    public float Rotation;

    /// <summary>Particle angular velocity in radians per second.</summary>
    public float AngularVelocity;

    /// <summary>Non-zero when the particle is alive; zero when dead or inactive.</summary>
    public uint Alive;

    /// <summary>Gets the particle's normalized age in the range <c>[0, 1]</c>.</summary>
    public readonly float NormalizedAge => Lifetime > 1e-6f ? Math.Clamp(Age / Lifetime, 0f, 1f) : 1f;
}
