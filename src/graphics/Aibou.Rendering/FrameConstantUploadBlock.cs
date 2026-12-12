using System.Runtime.InteropServices;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering;

/// <summary>
/// Per-draw constant buffer upload block combining frame constants, custom material data, and eight current and previous morph weights.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FrameConstantUploadBlock
{
    /// <summary>
    /// Standard per-draw frame constants (1408 bytes).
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
}
