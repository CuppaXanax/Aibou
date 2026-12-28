using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Represents a 3D rigid-body pose and whether the body is active.
/// </summary>
public readonly record struct PhysicsBodyTransform3D(Vector3 Position, Quaternion Rotation, bool IsAwake);
