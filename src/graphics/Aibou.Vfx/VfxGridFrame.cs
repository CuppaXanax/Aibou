using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Uniforms shared by all cells in a 2D/3D grid compute step.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VfxGridFrame
{
    /// <summary>Number of X cells, supplied by the dispatcher.</summary>
    public uint Width;
    /// <summary>Number of Y cells, supplied by the dispatcher.</summary>
    public uint Height;
    /// <summary>Number of Z cells, supplied by the dispatcher.</summary>
    public uint Depth;
    /// <summary>Author-specified random seed or step identifier.</summary>
    public uint Seed;
    /// <summary>Simulation time in seconds.</summary>
    public float Time;
    /// <summary>Step duration in seconds.</summary>
    public float DeltaTime;
    /// <summary>Reserved padding.</summary>
    public float Pad0;
    /// <summary>Reserved padding.</summary>
    public float Pad1;
    /// <summary>First four live controls.</summary>
    public Float4 Control0;
    /// <summary>Second four live controls.</summary>
    public Float4 Control1;
}
