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
    /// <summary>Gets auxiliary skin influences beyond the four stored inline in each vertex.</summary>
    public AibouSkinInfluence[] SkinInfluences { get; init; } = [];
    /// <summary>Gets per-vertex ranges into <see cref="SkinInfluences"/>; empty when no vertex exceeds four influences.</summary>
    public AibouSkinInfluenceRange[] SkinInfluenceRanges { get; init; } = [];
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
    public long EstimatedCpuBytes => Vertices.Length * (long)Unsafe.SizeOf<AibouVertex>() + Indices.Length * 4L
        + SkinInfluences.Length * (long)Unsafe.SizeOf<AibouSkinInfluence>()
        + SkinInfluenceRanges.Length * (long)Unsafe.SizeOf<AibouSkinInfluenceRange>();

    /// <summary>Validates that auxiliary skin influence ranges are well formed for this mesh.</summary>
    public void ValidateSkinInfluences()
    {
        if (SkinInfluenceRanges.Length != 0 && SkinInfluenceRanges.Length != Vertices.Length)
        {
            throw new InvalidDataException("Skin influence ranges must be empty or match the vertex count.");
        }
        if (SkinInfluenceRanges.Length == 0 && SkinInfluences.Length != 0)
        {
            throw new InvalidDataException("Packed skin influences require per-vertex ranges.");
        }
        foreach (AibouSkinInfluenceRange range in SkinInfluenceRanges)
        {
            if (range.Offset > (uint)SkinInfluences.Length ||
                range.Count > (uint)SkinInfluences.Length - range.Offset)
            {
                throw new InvalidDataException("Skin influence range exceeds the influence array.");
            }
        }
        foreach (AibouSkinInfluence influence in SkinInfluences)
        {
            if (!float.IsFinite(influence.Weight) || influence.Weight < 0f)
            {
                throw new InvalidDataException("Skin influence weights must be finite and non-negative.");
            }
        }
    }
}
