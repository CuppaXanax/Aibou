using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Configures a 3D hinge constraint allowing rotation around a single world-space axis with optional angular limits.
/// </summary>
public readonly record struct HingeConstraint3DDesc(
    PhysicsBodyHandle BodyA,
    PhysicsBodyHandle BodyB,
    Vector3 WorldAnchor,
    Vector3 WorldHingeAxis,
    float LimitsMinRadians = -MathF.PI,
    float LimitsMaxRadians = MathF.PI,
    float MaxFrictionTorque = 0f);
