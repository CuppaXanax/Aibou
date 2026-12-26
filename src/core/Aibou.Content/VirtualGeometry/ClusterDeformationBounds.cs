namespace Aibou.Content.VirtualGeometry;

/// <summary>Conservative skeletal and morph deformation bounds metadata for one <see cref="VirtualClusterNode"/>.</summary>
public readonly struct ClusterDeformationBounds
{
    /// <summary>Gets or sets the distinct bone indices with non-zero weight on any vertex in this cluster or its descendants.</summary>
    public uint[] BoneIndices { get; init; }
    /// <summary>Gets or sets the maximum sum of bone weights on any vertex in this cluster or its descendants.</summary>
    public float MaxWeightSum { get; init; }
    /// <summary>Gets or sets whether any vertex in this cluster or its descendants has zero total bone weight.</summary>
    public bool HasZeroWeightVertex { get; init; }
    /// <summary>Gets or sets non-zero per-target maximum morph displacements within this cluster or its descendants.</summary>
    public ClusterMorphBound[] MorphBounds { get; init; }
}
