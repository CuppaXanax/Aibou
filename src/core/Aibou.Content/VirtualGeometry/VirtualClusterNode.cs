using System.Numerics;
using System.Runtime.InteropServices;

namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Represents a single node in a hierarchical meshlet Cluster DAG with monotonic screen-space error bounds and normal-cone culling metadata.
/// Blittable (64 bytes) for direct upload to GPU structured buffers.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct VirtualClusterNode
{
    /// <summary>The bounds center.</summary>
    public Vector3 BoundsCenter;
    /// <summary>The bounds radius.</summary>
    public float BoundsRadius;

    /// <summary>The parent bounds center.</summary>
    public Vector3 ParentBoundsCenter;
    /// <summary>The parent bounds radius.</summary>
    public float ParentBoundsRadius;

    /// <summary>The index offset.</summary>
    public uint IndexOffset;
    /// <summary>The triangle count.</summary>
    public uint TriangleCount;
    /// <summary>The self error.</summary>
    public float SelfError;
    /// <summary>The parent error.</summary>
    public float ParentError;

    /// <summary>The LOD level.</summary>
    public uint LodLevel;
    /// <summary>Shared identifier for clusters in one parent refinement group.</summary>
    public uint GroupId;
    /// <summary>The material slot.</summary>
    public uint MaterialSlot;
    /// <summary>The reserved.</summary>
    public uint Reserved;
}
