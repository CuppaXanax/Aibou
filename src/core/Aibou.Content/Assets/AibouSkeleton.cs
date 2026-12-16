using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>Skeleton asset containing a joint hierarchy and optional humanoid head-joint mapping.</summary>
public sealed class AibouSkeleton
{
    /// <summary>The joint-palette index of the humanoid head, or -1 when unavailable.</summary>
    public int HeadBoneIndex { get; init; } = -1;
    /// <summary>Gets or sets the skeleton's display name.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the joints.</summary>
    public SkeletonJoint[] Joints { get; init; } = [];
}
