using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;

namespace Aibou.Rendering;

/// <summary>Eight active targets per t4 morph page.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ObjectMorphBlock
{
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
}
