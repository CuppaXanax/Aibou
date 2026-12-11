using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouModel
{
    public string Name { get; init; } = string.Empty;
    public string SourceUri { get; init; } = string.Empty;
    public AssetHandle<AibouMesh>[] Meshes { get; init; } = [];
    public AssetHandle<AibouMaterial>[] Materials { get; init; } = [];
    public ModelPrimitiveBinding[] Primitives { get; init; } = [];
    public BoundingBox Bounds { get; init; }
    public AssetHandle<AibouSkeleton> Skeleton { get; init; }
    public AssetHandle<AibouAnimationClip>[] Animations { get; init; } = [];
    public Dictionary<string, int> ExpressionMorphMap { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
