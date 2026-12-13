namespace Aibou.Physics;

/// <summary>
/// Unmanaged ECS component binding an entity to a 2D physics body in <see cref="IPhysicsWorld2D"/>.
/// </summary>
public struct RigidBody2DData
{
    /// <summary>The body.</summary>
    public PhysicsBodyHandle Body;
    /// <summary>The motion type.</summary>
    public BodyMotionType MotionType;

    /// <summary>Initializes a new instance of <see cref="RigidBody2DData"/>.</summary>
    public RigidBody2DData(PhysicsBodyHandle body, BodyMotionType motionType)
    {
        Body = body;
        MotionType = motionType;
    }
}
