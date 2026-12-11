using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>
/// Describes a bounded triangle cluster (meshlet) with culling sphere, normal cone, and simplification error metadata.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct MeshletCluster
{
    public uint VertexOffset;
    public uint TriangleOffset;
    public uint VertexCount;
    public uint TriangleCount;
    public BoundingSphere Bounds;
    public Vector3 ConeAxis;
    public float ConeCutoff;
    public float ParentError;
}
