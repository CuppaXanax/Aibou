using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering;

/// <summary>
/// Per-object structured buffer record uploaded once per active scene instance per frame to register <c>t4, space0</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ObjectDataBlock
{
    /// <summary>The transposed object-to-world matrix.</summary>
    public Matrix4x4 World;

    /// <summary>The transposed previous-frame object-to-world matrix.</summary>
    public Matrix4x4 PrevWorld;

    /// <summary>Extended per-material custom scalar slots (64 bytes, 4 × <c>float4</c>).</summary>
    public MaterialCustomArray MaterialCustom;

    /// <summary>Number of active morph targets selected for this object.</summary>
    public uint ActiveMorphCount;

    /// <summary>Base matrix index into the frame's shared bone palette buffer (0 when unskinned or using a per-draw offset).</summary>
    public uint BoneBaseIndex;

    /// <summary>Number of active bones for this object's skeleton (0 when unskinned).</summary>
    public uint BoneCount;

    /// <summary>First morph page in the object buffer.</summary>
    public uint MorphPageBase;

    /// <summary>Nonzero when the object has a previous rendered deformation pose suitable for motion vectors.</summary>
    public uint HasMotionHistory;

    /// <summary>Local-light link mask; zero receives all local lights.</summary>
    public uint MotionHistoryPadding0;

    /// <summary>Optional character page index, or zero when absent.</summary>
    public uint ExtraIndex;

    /// <summary>Bits 0, 1 and 2 select baked lightmap reception, auxiliary skin weights and water displacement.</summary>
    public uint MotionHistoryPadding2;

    internal uint LightLinkMask
    {
        readonly get => MotionHistoryPadding0;
        set => MotionHistoryPadding0 = value;
    }
}
