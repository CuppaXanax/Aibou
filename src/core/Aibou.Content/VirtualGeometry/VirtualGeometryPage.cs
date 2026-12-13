namespace Aibou.Content.VirtualGeometry;

/// <summary>
/// Describes a streamable fixed-size geometry page grouping contiguous clusters of a <see cref="VirtualGeometryMesh"/>.
/// </summary>
public readonly struct VirtualGeometryPage
{
    /// <summary>Gets or sets the page ID.</summary>
    public uint PageId { get; init; }
    /// <summary>Gets or sets the first cluster.</summary>
    public uint FirstCluster { get; init; }
    /// <summary>Gets or sets the cluster count.</summary>
    public uint ClusterCount { get; init; }
    /// <summary>Gets or sets the LOD level.</summary>
    public uint LodLevel { get; init; }
    /// <summary>Gets or sets the is root page.</summary>
    public bool IsRootPage { get; init; }
    /// <summary>Gets or sets the index byte count.</summary>
    public uint IndexByteCount { get; init; }
}
