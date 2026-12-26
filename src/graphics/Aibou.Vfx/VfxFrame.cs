using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Uniforms shared by all invocations in a simulation step.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VfxFrame
{
    /// <summary>Simulation time in seconds.</summary>
    public float Time;
    /// <summary>Step duration in seconds.</summary>
    public float DeltaTime;
    /// <summary>Number of slots, supplied by the dispatcher.</summary>
    public uint Count;
    /// <summary>Author-specified random seed.</summary>
    public uint Seed;
    /// <summary>First four live effect controls.</summary>
    public Float4 Control0;
    /// <summary>Second four live effect controls.</summary>
    public Float4 Control1;
}
