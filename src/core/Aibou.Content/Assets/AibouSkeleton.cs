using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouSkeleton
{
    /// <summary>The joint-palette index of the humanoid head, or -1 when unavailable.</summary>
    public int HeadBoneIndex { get; init; } = -1;
    public string Name { get; init; } = string.Empty;
    public SkeletonJoint[] Joints { get; init; } = [];
}
