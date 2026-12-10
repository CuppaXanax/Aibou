namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Describes a streamable fixed-size geometry page grouping contiguous clusters of a <see cref="VirtualGeometryMesh"/>.
/// </summary>
public readonly struct VirtualGeometryPage
{
    public uint PageId { get; init; }
    public uint FirstCluster { get; init; }
    public uint ClusterCount { get; init; }
    public uint LodLevel { get; init; }
    public bool IsRootPage { get; init; }
    public uint IndexByteCount { get; init; }
}
