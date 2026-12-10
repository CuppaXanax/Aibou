using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures a 3D distance constraint maintaining the separation between two world-space anchor points within [<see cref="MinDistance"/>, <see cref="MaxDistance"/>].
/// </summary>
public readonly record struct DistanceConstraint3DDesc(
    PhysicsBodyHandle BodyA,
    PhysicsBodyHandle BodyB,
    Vector3 WorldAnchorA,
    Vector3 WorldAnchorB,
    float MinDistance,
    float MaxDistance);
