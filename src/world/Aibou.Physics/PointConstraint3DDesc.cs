using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures a 3D ball-and-socket point constraint pinning two bodies at a shared world-space pivot.
/// </summary>
public readonly record struct PointConstraint3DDesc(
    PhysicsBodyHandle BodyA,
    PhysicsBodyHandle BodyB,
    Vector3 WorldPivot);
