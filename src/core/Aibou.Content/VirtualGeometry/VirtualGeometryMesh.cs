using System.Numerics;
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
    /// <summary>Gets or sets the morph targets carried by this virtual mesh.</summary>
    public AibouMorphTarget[] MorphTargets { get; init; } = [];
    /// <summary>Gets or sets auxiliary skin influences beyond the four stored inline in each vertex.</summary>
    public AibouSkinInfluence[] SkinInfluences { get; init; } = [];
    /// <summary>Gets or sets per-vertex ranges into <see cref="SkinInfluences"/>; empty when no vertex exceeds four influences.</summary>
    public AibouSkinInfluenceRange[] SkinInfluenceRanges { get; init; } = [];
    /// <summary>Gets or sets the head bone index for character shading, or -1 when unavailable.</summary>
    public int HeadBoneIndex { get; init; } = -1;
    /// <summary>Gets or sets whether this virtual mesh carries skeletal skinning data.</summary>
    public bool HasSkinning { get; init; }
    /// <summary>Gets whether this virtual mesh carries morph targets.</summary>
    public bool HasMorphTargets => MorphTargets.Length > 0;
    /// <summary>Gets whether this virtual mesh supports skeletal or morph deformation.</summary>
    public bool IsDeformable => HasSkinning || HasMorphTargets;
    /// <summary>Gets or sets per-cluster deformation bounds metadata parallel to <see cref="Clusters"/>; empty for static meshes.</summary>
    public ClusterDeformationBounds[] ClusterDeformationBounds { get; init; } = [];

    /// <summary>
    /// Computes a conservative local-space bounding sphere for one cluster under the supplied bone palette and morph weights.
    /// </summary>
    public BoundingSphere ComputeDeformedClusterBounds(
        int clusterIndex,
        ReadOnlySpan<Matrix4x4> boneMatrices,
        ReadOnlySpan<float> morphWeights)
    {
        if ((uint)clusterIndex >= (uint)Clusters.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(clusterIndex));
        }

        ref readonly VirtualClusterNode cluster = ref Clusters[clusterIndex];
        float radius = cluster.BoundsRadius;
        Vector3 center = cluster.BoundsCenter;

        bool hasMetadata = ClusterDeformationBounds.Length == Clusters.Length;
        if (hasMetadata)
        {
            ref readonly ClusterDeformationBounds meta = ref ClusterDeformationBounds[clusterIndex];
            if (!morphWeights.IsEmpty && meta.MorphBounds is { Length: > 0 })
            {
                float morphExpansion = 0f;
                for (int i = 0; i < meta.MorphBounds.Length; i++)
                {
                    ClusterMorphBound bound = meta.MorphBounds[i];
                    if (bound.TargetIndex < (uint)morphWeights.Length)
                    {
                        float weight = MathF.Abs(morphWeights[(int)bound.TargetIndex]);
                        if (float.IsFinite(weight) && weight > 0f)
                        {
                            morphExpansion += weight * bound.MaxDisplacement;
                        }
                    }
                }
                if (morphExpansion > 0f)
                {
                    radius = float.IsFinite(radius + morphExpansion)
                        ? MathF.BitIncrement(radius + morphExpansion)
                        : float.MaxValue;
                }
            }

            if (boneMatrices.IsEmpty)
            {
                return new BoundingSphere(center, radius);
            }

            return TransformSphereByBones(
                new BoundingSphere(center, radius),
                meta.BoneIndices,
                meta.MaxWeightSum,
                meta.HasZeroWeightVertex,
                boneMatrices);
        }

        if (boneMatrices.IsEmpty)
        {
            return new BoundingSphere(center, radius);
        }

        return TransformSphereConservative(new BoundingSphere(center, radius), in boneMatrices[0]);
    }

    /// <summary>
    /// Computes a conservative local-space bounding sphere for the entire mesh under the supplied bone palette and morph weights.
    /// </summary>
    public BoundingSphere ComputeDeformedBounds(
        ReadOnlySpan<Matrix4x4> boneMatrices,
        ReadOnlySpan<float> morphWeights)
    {
        if (Clusters.Length == 0)
        {
            BoundingSphere rest = Bounds.ToBoundingSphere();
            return boneMatrices.IsEmpty
                ? rest
                : TransformSphereConservative(rest, in boneMatrices[0]);
        }

        bool any = false;
        BoundingSphere combined = default;
        uint rootLod = (uint)System.Math.Max(0, MaxLodLevel);
        for (int i = 0; i < Clusters.Length; i++)
        {
            if (Clusters[i].LodLevel != rootLod)
            {
                continue;
            }
            BoundingSphere sphere = ComputeDeformedClusterBounds(i, boneMatrices, morphWeights);
            combined = any ? MergeSpheresConservative(combined, sphere) : sphere;
            any = true;
        }

        if (any)
        {
            return combined;
        }

        BoundingSphere fallback = Bounds.ToBoundingSphere();
        return boneMatrices.IsEmpty
            ? fallback
            : TransformSphereConservative(fallback, in boneMatrices[0]);
    }

    private static BoundingSphere TransformSphereByBones(
        BoundingSphere restSphere,
        uint[]? boneIndices,
        float maxWeightSum,
        bool hasZeroWeightVertex,
        ReadOnlySpan<Matrix4x4> boneMatrices)
    {
        int lastBone = boneMatrices.Length - 1;
        bool any = false;
        BoundingSphere combined = default;

        if (boneIndices is { Length: > 0 })
        {
            for (int i = 0; i < boneIndices.Length; i++)
            {
                int boneIndex = (int)System.Math.Min(boneIndices[i], (uint)lastBone);
                BoundingSphere transformed = TransformSphereConservative(restSphere, in boneMatrices[boneIndex]);
                combined = any ? MergeSpheresConservative(combined, transformed) : transformed;
                any = true;
            }
        }
        else if (!hasZeroWeightVertex)
        {
            combined = TransformSphereConservative(restSphere, in boneMatrices[0]);
            any = true;
        }

        if (hasZeroWeightVertex)
        {
            BoundingSphere originSphere = new(Vector3.Zero, 0.01f);
            combined = any ? MergeSpheresConservative(combined, originSphere) : originSphere;
            any = true;
        }

        if (!any)
        {
            return restSphere;
        }

        float weightScale = maxWeightSum > 1.0001f ? maxWeightSum : 1f;
        if (weightScale > 1f)
        {
            Vector3 scaledCenter = combined.Center * weightScale;
            float scaledRadius = combined.Radius * weightScale + combined.Center.Length() * (weightScale - 1f);
            if (IsFinite(scaledCenter) && float.IsFinite(scaledRadius))
            {
                return new BoundingSphere(scaledCenter, MathF.BitIncrement(scaledRadius));
            }
        }

        return combined;
    }

    private static BoundingSphere TransformSphereConservative(BoundingSphere sphere, in Matrix4x4 matrix)
    {
        Vector3 center = Vector3.Transform(sphere.Center, matrix);
        float scale = MaxAxisScale(in matrix);
        float radius = MathF.Max(0.01f, sphere.Radius * scale);
        if (!IsFinite(center) || !float.IsFinite(radius))
        {
            return sphere;
        }
        return new BoundingSphere(center, MathF.BitIncrement(radius));
    }

    private static BoundingSphere MergeSpheresConservative(BoundingSphere a, BoundingSphere b)
    {
        Vector3 delta = b.Center - a.Center;
        float distance = delta.Length();
        if (!float.IsFinite(distance))
        {
            return a;
        }
        if (distance + b.Radius <= a.Radius)
        {
            return a;
        }
        if (distance + a.Radius <= b.Radius)
        {
            return b;
        }
        if (distance <= 1e-20f)
        {
            return new BoundingSphere(a.Center, MathF.BitIncrement(MathF.Max(a.Radius, b.Radius)));
        }

        float radius = (distance + a.Radius + b.Radius) * 0.5f;
        Vector3 center = a.Center + delta * ((radius - a.Radius) / distance);
        if (!IsFinite(center) || !float.IsFinite(radius))
        {
            return a;
        }
        return new BoundingSphere(center, MathF.BitIncrement(radius));
    }

    private static float MaxAxisScale(in Matrix4x4 matrix) => MathF.Max(
        Vector3.TransformNormal(Vector3.UnitX, matrix).Length(),
        MathF.Max(
            Vector3.TransformNormal(Vector3.UnitY, matrix).Length(),
            Vector3.TransformNormal(Vector3.UnitZ, matrix).Length()));

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}
