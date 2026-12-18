using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Mesh asset containing indexed vertices, LOD ranges, bounds, and optional morph targets.</summary>
public sealed class AibouMesh
{
    /// <summary>The head joint index for this mesh's skin, or -1 when unavailable.</summary>
    public int HeadBoneIndex { get; set; } = -1;
    /// <summary>Gets or sets the mesh's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the vertices.</summary>
    public AibouVertex[] Vertices { get; init; } = [];
    /// <summary>Gets or sets the indices.</summary>
    public uint[] Indices { get; init; } = [];
    /// <summary>Gets or sets the lods.</summary>
    public MeshLod[] Lods { get; init; } = [];
    /// <summary>Gets or sets the bounds.</summary>
    public BoundingBox Bounds { get; init; }
    /// <summary>Gets or sets the morph targets.</summary>
    public AibouMorphTarget[] MorphTargets { get; init; } = [];
    /// <summary>Gets precomputed outline normals used by cooked runtime meshes.</summary>
    public Vector3[] SmoothedNormals { get; init; } = [];
    /// <summary>Gets the estimated CPU bytes.</summary>
    public long EstimatedCpuBytes => Vertices.Length * (long)Unsafe.SizeOf<AibouVertex>() + Indices.Length * 4L;
}
