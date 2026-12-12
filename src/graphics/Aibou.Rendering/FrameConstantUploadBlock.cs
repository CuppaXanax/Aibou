using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering;

/// <summary>
/// Per-draw constant buffer upload block combining frame constants, custom material data, and eight current and previous morph weights.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FrameConstantUploadBlock
{
    /// <summary>
    /// Standard per-draw frame constants (1424 bytes).
    /// </summary>
    public FrameConstantBlock Frame;

    /// <summary>
    /// Extended per-material custom scalar slots (64 bytes, 4 × <c>float4</c>).
    /// </summary>
    public MaterialCustomArray MaterialCustom;

    /// <summary>Current morph weights 0-3.</summary>
    public System.Numerics.Vector4 MorphWeightsCurr0;

    /// <summary>Current morph weights 4-7.</summary>
    public System.Numerics.Vector4 MorphWeightsCurr1;

    /// <summary>Previous morph weights 0-3.</summary>
    public System.Numerics.Vector4 MorphWeightsPrev0;

    /// <summary>Previous morph weights 4-7.</summary>
    public System.Numerics.Vector4 MorphWeightsPrev1;

    /// <summary>Selected morph target indices 0-3.</summary>
    public UInt4 MorphIndices0;

    /// <summary>Selected morph target indices 4-7.</summary>
    public UInt4 MorphIndices1;

    /// <summary>Per-draw head-bone forward direction.</summary>
    public System.Numerics.Vector4 HeadForward;

    /// <summary>Per-draw head-bone right direction.</summary>
    public System.Numerics.Vector4 HeadRight;

    /// <summary>Dedicated hair highlight RGB and outline lighting mix.</summary>
    public System.Numerics.Vector4 HairSpecColor;

    /// <summary>Explicit outline RGB and enabled marker.</summary>
    public System.Numerics.Vector4 OutlineColor;

    /// <summary>Virtual viewport dimensions for vertex grid snapping, or zero to disable.</summary>
    public System.Numerics.Vector4 VertexSnapResolution;

    /// <summary>Active viewport rectangle in render-target pixels (x, y, width, height).</summary>
    public System.Numerics.Vector4 ViewportRect;

    /// <summary>Per-character normalized SDF face light direction; zero uses sunlight.</summary>
    public System.Numerics.Vector4 FaceLightDirection;

    /// <summary>Art-directed depth-rim normal offset and depth threshold in XY.</summary>
    public System.Numerics.Vector4 DepthRimParams;

    /// <summary>Maximum hair-shadow depth and eye-overlay opacity in XY.</summary>
    public System.Numerics.Vector4 HairOverlayParams;

    /// <summary>Per-vertex depth cue start and end distances in XY.</summary>
    public System.Numerics.Vector4 FogParams;

    /// <summary>The depth-cue target color in RGB.</summary>
    public System.Numerics.Vector4 FogColor;

    /// <summary>Number of active morph targets selected for this draw.</summary>
    public uint ActiveMorphCount;

    /// <summary>Constant-buffer alignment padding.</summary>
    public uint Padding0;

    /// <summary>Constant-buffer alignment padding.</summary>
    public uint Padding1;

    /// <summary>Constant-buffer alignment padding.</summary>
    public uint Padding2;
}
