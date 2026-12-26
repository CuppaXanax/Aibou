using System.Numerics;

namespace Aibou.Content.VirtualGeometry;

/// <summary>Conservative skeletal and morph deformation bounds metadata for one <see cref="VirtualClusterNode"/>.</summary>
public readonly struct ClusterDeformationBounds
{
    /// <summary>Bounds the stretch of a unit direction, including shear from composed joint transforms.</summary>
    public static float MaximumStretch(in Matrix4x4 transform)
    {
        var x = new Vector3(transform.M11, transform.M12, transform.M13);
        var y = new Vector3(transform.M21, transform.M22, transform.M23);
        var z = new Vector3(transform.M31, transform.M32, transform.M33);
        // The largest absolute row sum of M*M^T bounds the squared singular values.
        float xy = MathF.Abs(Vector3.Dot(x, y));
        float xz = MathF.Abs(Vector3.Dot(x, z));
        float yz = MathF.Abs(Vector3.Dot(y, z));
        return MathF.Sqrt(MathF.Max(x.LengthSquared() + xy + xz,
            MathF.Max(y.LengthSquared() + xy + yz, z.LengthSquared() + xz + yz)));
    }

    /// <summary>Gets or sets the distinct bone indices with non-zero weight on any vertex in this cluster or its descendants.</summary>
    public uint[] BoneIndices { get; init; }
    /// <summary>Gets or sets the maximum sum of bone weights on any vertex in this cluster or its descendants.</summary>
    public float MaxWeightSum { get; init; }
    /// <summary>Gets or sets whether any vertex in this cluster or its descendants has zero total bone weight.</summary>
    public bool HasZeroWeightVertex { get; init; }
    /// <summary>Gets or sets non-zero per-target maximum morph displacements within this cluster or its descendants.</summary>
    public ClusterMorphBound[] MorphBounds { get; init; }
}
