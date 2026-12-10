using System.Numerics;

namespace Aibou.Physics;

/// <summary>
/// Represents a single 3D collision or sensor trigger event emitted into the physics contact queue.
/// </summary>
public readonly record struct ContactEvent3D(
    PhysicsBodyHandle BodyA,
    PhysicsBodyHandle BodyB,
    ContactEventType Type,
    Vector3 Normal,
    float PenetrationDepth,
    bool IsSensor);
