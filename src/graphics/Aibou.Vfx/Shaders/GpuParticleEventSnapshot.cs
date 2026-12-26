using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx.Shaders;

/// <summary>16-byte previous-step snapshot for GPU event detection.</summary>
[StructLayout(LayoutKind.Sequential, Size = 16)]
internal struct GpuParticleEventSnapshot
{
    public Float3 Position;
    public uint Alive;
}
