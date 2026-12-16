using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>One joint in a skeleton hierarchy, with its rest transform and inverse bind matrix.</summary>
public sealed class SkeletonJoint
{
    /// <summary>Gets or sets the joint's name in the source skeleton.</summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>Gets or sets the parent index.</summary>
    public int ParentIndex { get; init; } = -1;
    /// <summary>The primary palette joint sharing this glTF node, or -1 for a primary joint.</summary>
    public int PrimaryJointIndex { get; init; } = -1;
    /// <summary>Gets or sets the inverse bind matrix.</summary>
    public Matrix4x4 InverseBindMatrix { get; init; } = Matrix4x4.Identity;
    /// <summary>Gets or sets the rest local transform.</summary>
    public Transform RestLocalTransform { get; init; } = Transform.Identity;
    /// <summary>Gets or sets the humanoid bone name.</summary>
    public string? HumanoidBoneName { get; init; }
}
