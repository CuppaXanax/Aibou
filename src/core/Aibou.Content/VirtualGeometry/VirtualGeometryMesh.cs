using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Stores a compiled multi-level virtualized geometry Cluster DAG ready for GPU-driven LOD-cut selection and visibility-buffer rasterization.
/// </summary>
public sealed class VirtualGeometryMesh
{
    /// <summary>Gets or sets the source mesh's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the vertices.</summary>
    public AibouVertex[] Vertices { get; init; } = [];
    /// <summary>Gets or sets the indices.</summary>
    public uint[] Indices { get; init; } = [];
    /// <summary>Gets or sets the clusters.</summary>
    public VirtualClusterNode[] Clusters { get; init; } = [];
    /// <summary>
    /// Gets or sets the direct parent cluster indices for each cluster. Parent clusters are listed
    /// in ascending LOD order and may contain multiple entries when a group is split across clusters.
    /// Root clusters have an empty entry.
    /// </summary>
    public uint[][] ParentClustersByCluster { get; init; } = [];
    /// <summary>Gets or sets the max LOD level.</summary>
    public int MaxLodLevel { get; init; }
    /// <summary>Gets or sets the bounds.</summary>
    public BoundingBox Bounds { get; init; }
}
