namespace Aibou.Physics;

/// <summary>
/// Unmanaged ECS component binding an entity to a 3D physics body in <see cref="IPhysicsWorld3D"/>.
/// </summary>
public struct RigidBody3DData
{
    /// <summary>The body.</summary>
    public PhysicsBodyHandle Body;
    /// <summary>The motion type.</summary>
    public BodyMotionType MotionType;

    /// <summary>Initializes a new instance of <see cref="RigidBody3DData"/>.</summary>
    public RigidBody3DData(PhysicsBodyHandle body, BodyMotionType motionType)
    {
        Body = body;
        MotionType = motionType;
    }
}
