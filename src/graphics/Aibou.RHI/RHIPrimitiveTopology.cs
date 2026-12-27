using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Specifies RHI primitive topology values.</summary>
public enum RHIPrimitiveTopology : byte
{
    /// <summary>List of independent triangles.</summary>
    TriangleList = 0,

    /// <summary>List of independent line segments.</summary>
    LineList = 1
}
