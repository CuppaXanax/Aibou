using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Metadata packed at the shader constant binding for indexed VFX mesh geometry.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VFXMeshInfo
{
    /// <summary>Vertex count in X and index count in Y.</summary>
    public UInt4 Counts;
}
