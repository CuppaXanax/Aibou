using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

public sealed class SkeletonJoint
{
    public string Name { get; init; } = string.Empty;
    public int ParentIndex { get; init; } = -1;
    /// <summary>The primary palette joint sharing this glTF node, or -1 for a primary joint.</summary>
    public int PrimaryJointIndex { get; init; } = -1;
    public Matrix4x4 InverseBindMatrix { get; init; } = Matrix4x4.Identity;
    public Transform RestLocalTransform { get; init; } = Transform.Identity;
    public string? HumanoidBoneName { get; init; }
}
