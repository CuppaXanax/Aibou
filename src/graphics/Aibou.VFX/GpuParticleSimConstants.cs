using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>
/// Blittable 64-byte uniform constant buffer driving GPU particle simulation compute dispatches.
/// </summary>
[StructLayout(LayoutKind.Sequential, Size = 64)]
public struct GpuParticleSimConstants
{
    /// <summary>Gravity vector in <c>xyz</c> and simulation time step in <c>w</c>.</summary>
    public Float4 GravityAndDeltaTime;

    /// <summary>Drag coefficient in <c>x</c>, floor plane height in <c>y</c>, bounce restitution in <c>z</c>, and elapsed time in <c>w</c>.</summary>
    public Float4 DragFloorBounceAndTime;

    /// <summary>Sinusoidal turbulence strength in <c>x</c> with reserved padding in <c>yzw</c>.</summary>
    public Float4 TurbulenceAndPad;

    /// <summary>Total number of particle slots in the simulation buffer.</summary>
    public uint ParticleCount;

    /// <summary>Non-zero to enable horizontal floor plane collision and bounce.</summary>
    public uint EnableFloorCollision;

    /// <summary>Reserved 16-byte alignment padding.</summary>
    public uint Pad0;

    /// <summary>Reserved 16-byte alignment padding.</summary>
    public uint Pad1;
}
