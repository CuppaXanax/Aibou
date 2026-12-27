using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Vfx;

/// <summary>GPU vertex layout for VFX mesh-surface queries.</summary>
[StructLayout(LayoutKind.Sequential, Size = 32)]
public struct VfxMeshVertex
{
    /// <summary>Position in mesh-local coordinates.</summary>
    public Vector3 Position;
    /// <summary>Vertex normal in mesh-local coordinates.</summary>
    public Vector3 Normal;
    /// <summary>Base-color texture coordinate.</summary>
    public Vector2 Uv;
}
