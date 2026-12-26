using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Shader-compatible view of one <see cref="VfxParticle"/> slot, including inactive slots.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VfxPoint
{
    /// <summary>Simulation-space position.</summary>
    public Float3 Position;
    /// <summary>Seconds since birth.</summary>
    public float Age;
    /// <summary>Simulation-space velocity.</summary>
    public Float3 Velocity;
    /// <summary>Lifetime in seconds.</summary>
    public float Lifetime;
    /// <summary>Linear RGBA.</summary>
    public Float4 Color;
    /// <summary>Particle diameter.</summary>
    public float Size;
    /// <summary>Roll in radians.</summary>
    public float Rotation;
    /// <summary>Roll speed in radians per second.</summary>
    public float AngularVelocity;
    /// <summary>Zero for inactive slots.</summary>
    public uint Alive;
}
