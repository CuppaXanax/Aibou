using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Stores a compiled multi-level virtualized geometry Cluster DAG ready for GPU-driven LOD-cut selection and visibility-buffer rasterization.
/// </summary>
public sealed class VirtualGeometryMesh
{
    public string Name { get; init; } = string.Empty;
    public AibouVertex[] Vertices { get; init; } = [];
    public uint[] Indices { get; init; } = [];
    public VirtualClusterNode[] Clusters { get; init; } = [];
    public int MaxLodLevel { get; init; }
    public BoundingBox Bounds { get; init; }
}
