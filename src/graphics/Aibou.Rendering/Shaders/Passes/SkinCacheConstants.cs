using System.Runtime.InteropServices;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Per-dispatch root constant block for <see cref="SkinCacheComputeShader"/> (4 DWORDs).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SkinCacheConstants
{
    /// <summary>Number of vertices in the source mesh.</summary>
    public uint VertexCount;

    /// <summary>Frame object with its bone palette and morph pages.</summary>
    public uint ObjectIndex;

    /// <summary>Destination base vertex offset inside the shared GPU skin cache buffer.</summary>
    public uint DstVertexOffset;

    /// <summary>Vertex stride of the morph delta buffer (0 when no morph targets are present).</summary>
    public uint MorphVertexCount;
}
