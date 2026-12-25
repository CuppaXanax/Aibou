using System.Runtime.InteropServices;

namespace Aibou.Rendering.Materials;

/// <summary>
/// GPU-layout per-draw parameter block occupying 8 DWORDs (32 bytes) immediately following <see cref="MaterialGpuParams"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct DrawGpuParams
{
    /// <summary>
    /// Number of active skinning bone matrices for this draw call.
    /// </summary>
    public uint BoneCount;

    /// <summary>
    /// Primary morph target weight.
    /// </summary>
    public float Morph0;

    /// <summary>
    /// Per-draw bit flags (for example double-sided or legacy shading bits).
    /// </summary>
    public uint DrawFlags;

    /// <summary>
    /// Number of active morph targets, or the visibility-remap descriptor index for remapped draws.
    /// </summary>
    public uint Reserved;

    /// <summary>
    /// Number of morph targets uploaded for the mesh.
    /// </summary>
    public uint MorphTargetCount;

    /// <summary>
    /// Number of vertices in each morph target.
    /// </summary>
    public uint MorphVertexCount;

    /// <summary>
    /// Index of this draw's per-object record in the frame's <c>objectData</c> structured buffer.
    /// </summary>
    public uint ObjectIndex;

    /// <summary>
    /// One for pre-deformed vertices with previous object-space position in the blend weights.
    /// </summary>
    public uint Padding1;
}
