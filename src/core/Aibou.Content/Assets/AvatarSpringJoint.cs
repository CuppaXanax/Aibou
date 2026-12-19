using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>Per-joint spring settings in normalized model space, using meters for distances.</summary>
public readonly record struct AvatarSpringJoint(int JointIndex, float HitRadius, float Stiffness, float GravityPower, Vector3 GravityDirection, float DragForce);
