using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Model asset that groups mesh and material handles with primitive bindings, scene nodes, skeleton, animations, and expressions.</summary>
public sealed class AibouModel
{
    /// <summary>Gets or sets the model's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the source URI.</summary>
    public string SourceUri { get; init; } = string.Empty;
    /// <summary>Gets or sets the meshes.</summary>
    public AssetHandle<AibouMesh>[] Meshes { get; init; } = [];
    /// <summary>Gets or sets the materials.</summary>
    public AssetHandle<AibouMaterial>[] Materials { get; init; } = [];
    /// <summary>Gets or sets the primitives.</summary>
    public ModelPrimitiveBinding[] Primitives { get; init; } = [];
    /// <summary>Gets the default rigid scene in parent-first order, or an empty array for flat or skinned assets.</summary>
    public ModelNode[] Nodes { get; init; } = [];
    /// <summary>Gets or sets the bounds.</summary>
    public BoundingBox Bounds { get; init; }
    /// <summary>Gets or sets the skeleton.</summary>
    public AssetHandle<AibouSkeleton> Skeleton { get; init; }
    /// <summary>Gets or sets the animations.</summary>
    public AssetHandle<AibouAnimationClip>[] Animations { get; init; } = [];
    /// <summary>Gets or sets the expression morph map.</summary>
    public Dictionary<string, int> ExpressionMorphMap { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
