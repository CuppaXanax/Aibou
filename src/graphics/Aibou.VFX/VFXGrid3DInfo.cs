using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Metadata packed at the shader constant binding for a 3D float4 field.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct VFXGrid3DInfo
{
    /// <summary>World origin in XYZ and sample spacing in W.</summary>
    public Float4 OriginSpacing;
    /// <summary>Grid dimensions in XYZ.</summary>
    public UInt4 Dimensions;
}
