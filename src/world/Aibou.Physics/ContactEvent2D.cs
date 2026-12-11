namespace Aibou.Physics;

/// <summary>
/// Represents a single 2D collision or sensor trigger event emitted into the 2D physics contact queue.
/// </summary>
public readonly record struct ContactEvent2D(
    PhysicsBodyHandle BodyA,
    PhysicsBodyHandle BodyB,
    ContactEventType Type,
    bool IsSensor);
