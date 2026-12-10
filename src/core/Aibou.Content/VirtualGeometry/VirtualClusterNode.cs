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
    public Vector3 BoundsCenter;
    public float BoundsRadius;

    public Vector3 ParentBoundsCenter;
    public float ParentBoundsRadius;

    public uint IndexOffset;
    public uint TriangleCount;
    public float SelfError;
    public float ParentError;

    public uint LodLevel;
    public uint GroupId;
    public uint MaterialSlot;
    public uint Reserved;
}
