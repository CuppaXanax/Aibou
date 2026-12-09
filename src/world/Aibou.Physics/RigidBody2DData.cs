namespace Aibou.Physics;

/// <summary>
/// Unmanaged ECS component binding an entity to a 2D physics body in <see cref="IPhysicsWorld2D"/>.
/// </summary>
public struct RigidBody2DData
{
    public PhysicsBodyHandle Body;
    public BodyMotionType MotionType;

    public RigidBody2DData(PhysicsBodyHandle body, BodyMotionType motionType)
    {
        Body = body;
        MotionType = motionType;
    }
}
