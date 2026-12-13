using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI vertex format values.</summary>
public enum RhiVertexFormat : byte
{
    /// <summary>The float 2 option.</summary>
    Float2 = 0,
    /// <summary>The float 3 option.</summary>
    Float3 = 1,
    /// <summary>The float 4 option.</summary>
    Float4 = 2,
    /// <summary>The u int 4 option.</summary>
    UInt4 = 3,
    /// <summary>The u norm 8 x 4 option.</summary>
    UNorm8x4 = 4,
    /// <summary>The u norm 16 x 2 option.</summary>
    UNorm16x2 = 5
}
