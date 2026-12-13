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
    /// <summary>The vertex offset.</summary>
    public uint VertexOffset;
    /// <summary>The triangle offset.</summary>
    public uint TriangleOffset;
    /// <summary>The vertex count.</summary>
    public uint VertexCount;
    /// <summary>The triangle count.</summary>
    public uint TriangleCount;
    /// <summary>The bounds.</summary>
    public BoundingSphere Bounds;
    /// <summary>The cone axis.</summary>
    public Vector3 ConeAxis;
    /// <summary>The cone cutoff.</summary>
    public float ConeCutoff;
    /// <summary>The parent error.</summary>
    public float ParentError;
}
