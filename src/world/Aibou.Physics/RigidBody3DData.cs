namespace Aibou.Physics;

/// <summary>
/// Unmanaged ECS component binding an entity to a 3D physics body in <see cref="IPhysicsWorld3D"/>.
/// </summary>
public struct RigidBody3DData
{
    public PhysicsBodyHandle Body;
    public BodyMotionType MotionType;

    public RigidBody3DData(PhysicsBodyHandle body, BodyMotionType motionType)
    {
        Body = body;
        MotionType = motionType;
    }
}
