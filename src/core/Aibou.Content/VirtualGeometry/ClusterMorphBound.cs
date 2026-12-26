namespace Aibou.Content.VirtualGeometry;

/// <summary>Conservative upper bound on morph-target position displacement for one cluster.</summary>
public readonly struct ClusterMorphBound
{
    /// <summary>Gets or sets the zero-based index into <see cref="VirtualGeometryMesh.MorphTargets"/>.</summary>
    public uint TargetIndex { get; init; }
    /// <summary>Gets or sets the conservative upper bound on Euclidean position delta magnitude for vertices in this cluster.</summary>
    public float MaxDisplacement { get; init; }
}
