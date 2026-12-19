using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Axis is a signed unit vector in the destination joint's local space.</summary>
public readonly record struct AvatarConstraint(int JointIndex, int SourceJointIndex, AvatarConstraintKind Kind, Vector3 Axis, float Weight);
