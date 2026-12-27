using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>GPU-compatible argument layout for one indexed indirect draw command.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RHIDrawIndexedIndirectArgs
{
    /// <summary>The index count per instance.</summary>
    public uint IndexCountPerInstance;
    /// <summary>The instance count.</summary>
    public uint InstanceCount;
    /// <summary>The start index location.</summary>
    public uint StartIndexLocation;
    /// <summary>The base vertex location.</summary>
    public int BaseVertexLocation;
    /// <summary>The start instance location.</summary>
    public uint StartInstanceLocation;
}
