using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx.Shaders;

/// <summary>64-byte GPU-resident event route descriptor.</summary>
[StructLayout(LayoutKind.Sequential, Size = 64)]
internal struct GpuEventRouteDesc
{
    public uint EventKind;
    public uint TargetPoolIndex;
    public uint SpawnCount;
    public float InheritVelocity;

    public float LifetimeMin;
    public float LifetimeMax;
    public float SpeedMin;
    public float SpeedMax;

    public Float4 Color;

    public float SizeMin;
    public float SizeMax;
    public float AngularVelocityMin;
    public float AngularVelocityMax;
}
