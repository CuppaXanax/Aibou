using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures a 3D swing-twist constraint (such as a ragdoll shoulder, hip, or spine joint) with independent cone and twist limits.
/// </summary>
public readonly record struct SwingTwistConstraint3DDesc(
    PhysicsBodyHandle BodyA,
    PhysicsBodyHandle BodyB,
    Vector3 WorldPivot,
    Vector3 WorldTwistAxis,
    float NormalHalfConeAngleRadians = 0.7f,
    float PlaneHalfConeAngleRadians = 0.7f,
    float TwistMinAngleRadians = -0.5f,
    float TwistMaxAngleRadians = 0.5f);
