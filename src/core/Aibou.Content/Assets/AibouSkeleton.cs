using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class AibouSkeleton
{
    public string Name { get; init; } = string.Empty;
    public SkeletonJoint[] Joints { get; init; } = [];
}
