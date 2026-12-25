using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;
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

    /// <summary>Current morph weights 0-3.</summary>
    public Vector4 MorphWeightsCurr0;

    /// <summary>Current morph weights 4-7.</summary>
    public Vector4 MorphWeightsCurr1;

    /// <summary>Previous morph weights 0-3.</summary>
    public Vector4 MorphWeightsPrev0;

    /// <summary>Previous morph weights 4-7.</summary>
    public Vector4 MorphWeightsPrev1;

    /// <summary>Selected morph target indices 0-3.</summary>
    public UInt4 MorphIndices0;

    /// <summary>Selected morph target indices 4-7.</summary>
    public UInt4 MorphIndices1;

    /// <summary>Per-object head-bone forward direction.</summary>
    public Vector4 HeadForward;

    /// <summary>Per-object head-bone right direction.</summary>
    public Vector4 HeadRight;

    /// <summary>Dedicated hair highlight RGB and outline lighting mix.</summary>
    public Vector4 HairSpecColor;

    /// <summary>Explicit outline RGB and enabled marker.</summary>
    public Vector4 OutlineColor;

    /// <summary>Per-character normalized SDF face light direction; zero uses sunlight. W marks an auxiliary skin stream.</summary>
    public Vector4 FaceLightDirection;

    /// <summary>Art-directed depth-rim normal offset and depth threshold in XY, hair shadow offset and strength in ZW.</summary>
    public Vector4 DepthRimParams;

    /// <summary>Maximum hair-shadow depth, eye-overlay opacity, eye occlusion bias, and minimum outline width in pixels.</summary>
    public Vector4 HairOverlayParams;

    /// <summary>Toon subsurface scatter color in XYZ and band strength in W.</summary>
    public Vector4 ToonSubsurfaceColor;

    /// <summary>Toon subsurface thickness, wrap, transmission strength, and transmission focus.</summary>
    public Vector4 ToonSubsurfaceParams;

    /// <summary>Toon diffusion radii in millimetres in XYZ and profile falloff in W.</summary>
    public Vector4 ToonSubsurfaceProfile;

    /// <summary>Toon unlit exposure and shade amount in XY, transmission entry depth and distortion in ZW.</summary>
    public Vector4 ToonShadingParams;

    /// <summary>Number of active morph targets selected for this object.</summary>
    public uint ActiveMorphCount;

    /// <summary>Base matrix index into the frame's shared bone palette buffer (0 when unskinned or using a per-draw offset).</summary>
    public uint BoneBaseIndex;

    /// <summary>Number of active bones for this object's skeleton (0 when unskinned).</summary>
    public uint BoneCount;

    /// <summary>First continuation record after the eight inline morphs in the same object buffer.</summary>
    public uint MorphPageBase;

    /// <summary>Nonzero when the object has a previous rendered deformation pose suitable for motion vectors.</summary>
    public uint HasMotionHistory;

    /// <summary>Local-light link mask; zero receives all local lights.</summary>
    public uint MotionHistoryPadding0;

    /// <summary>Padding that aligns the shader structured-buffer record to a 16-byte stride boundary.</summary>
    public uint MotionHistoryPadding1;

    /// <summary>Padding that aligns the shader structured-buffer record to a 16-byte stride boundary.</summary>
    public uint MotionHistoryPadding2;

    internal uint LightLinkMask
    {
        readonly get => MotionHistoryPadding0;
        set => MotionHistoryPadding0 = value;
    }
}
