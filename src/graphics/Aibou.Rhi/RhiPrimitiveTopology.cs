using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Specifies RHI primitive topology values.</summary>
public enum RhiPrimitiveTopology : byte
{
    /// <summary>List of independent triangles.</summary>
    TriangleList = 0,

    /// <summary>List of independent line segments.</summary>
    LineList = 1
}
