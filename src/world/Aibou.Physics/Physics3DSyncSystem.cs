using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Advances <see cref="IPhysicsWorld3D"/> during <see cref="TickPhase.FixedPhysics"/> and synchronizes dynamic body transforms back into <see cref="TransformStorage"/>.
/// </summary>
public sealed class Physics3DSyncSystem(IPhysicsWorld3D physics) : IWorldSystem
{
    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;
    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Write<RigidBody3DData>()
        .Write<Transform3DAccess>();
    /// <summary>Gets or sets the last synced body count.</summary>
    public int LastSyncedBodyCount { get; private set; }

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(EntityWorld world, float deltaTime)
    {
        var table = world.Table<RigidBody3DData>();
        var bodies = table.Values;
        var entities = table.Entities;
        var transforms = world.Transforms;

        // Drive kinematic bodies from ECS transforms into physics before stepping.
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType != BodyMotionType.Kinematic || !bodies[i].Body.IsValid)
            {
                continue;
            }

            int slot = entities[i].SlotIndex;
            physics.MoveKinematic(
                bodies[i].Body,
                transforms.GetPositionRef(slot),
                transforms.GetRotationRef(slot),
                deltaTime);
        }

        physics.Step(deltaTime);

        // Synchronize awake dynamic bodies back from physics into ECS transforms.
        int synced = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType != BodyMotionType.Dynamic || !bodies[i].Body.IsValid)
            {
                continue;
            }

            if (!physics.IsAwake(bodies[i].Body))
            {
                continue;
            }

            int slot = entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = physics.GetPosition(bodies[i].Body);
            transforms.GetRotationRef(slot) = physics.GetRotation(bodies[i].Body);
            transforms.MarkDirty(slot);
            synced++;
        }
        LastSyncedBodyCount = synced;
    }
}
