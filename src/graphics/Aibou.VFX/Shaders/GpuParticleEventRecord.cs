using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX.Shaders;

/// <summary>32-byte GPU-resident particle event payload.</summary>
[StructLayout(LayoutKind.Sequential, Size = 32)]
internal struct GpuParticleEventRecord
{
    public Float3 Position;
    public uint Kind;
    public Float3 Velocity;
    public uint RouteIndex;
}
