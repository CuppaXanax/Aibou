using System.Runtime.InteropServices;
using Aibou.Rendering.Materials;

namespace Aibou.Rendering;

/// <summary>
/// Per-draw constant buffer upload block combining <see cref="FrameConstantBlock"/> (1408 bytes) and <see cref="MaterialCustomArray"/> (64 bytes) within the 1536-byte aligned stride.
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
}
