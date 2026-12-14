using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Rendering.Shaders.Passes;

/// <summary>
/// Per-dispatch root constant block for <see cref="SkinCacheComputeShader"/> (24 DWORDs = 96 bytes, fits in root slot 0).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SkinCacheConstants
{
    /// <summary>Number of vertices in the source mesh.</summary>
    public uint VertexCount;

    /// <summary>Base matrix index into the frame's shared bone palette buffer.</summary>
    public uint BoneBaseIndex;

    /// <summary>Number of bones in this character's skeleton (0 for morph-only meshes).</summary>
    public uint BoneCount;

    /// <summary>Destination base vertex offset inside the shared GPU skin cache buffer.</summary>
    public uint DstVertexOffset;

    /// <summary>Vertex stride of the morph delta buffer (0 when no morph targets are present).</summary>
    public uint MorphVertexCount;

    /// <summary>Number of active morph targets to blend (0..8).</summary>
    public uint ActiveMorphCount;

    /// <summary>Reserved alignment padding.</summary>
    public uint Pad0;

    /// <summary>Reserved alignment padding.</summary>
    public uint Pad1;

    /// <summary>Selected morph target indices 0..3.</summary>
    public UInt4 MorphIndices0;

    /// <summary>Selected morph target indices 4..7.</summary>
    public UInt4 MorphIndices1;

    /// <summary>Current morph target weights 0..3.</summary>
    public Float4 MorphWeights0;

    /// <summary>Current morph target weights 4..7.</summary>
    public Float4 MorphWeights1;
}
