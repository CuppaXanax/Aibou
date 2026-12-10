using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Advances <see cref="IPhysicsWorld3D"/> during <see cref="TickPhase.FixedPhysics"/> and synchronizes dynamic body transforms back into <see cref="TransformStorage"/>.
/// </summary>
public sealed class Physics3DSyncSystem(IPhysicsWorld3D physics) : IWorldSystem
{
    public TickPhase Phase => TickPhase.FixedPhysics;
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<RigidBody3DData>();
    public int LastSyncedBodyCount { get; private set; }

    public void Execute(Aibou.World.World world, float deltaTime)
    {
        physics.Step(deltaTime);

        var table = world.Table<RigidBody3DData>();
        var bodies = table.Values;
        var entities = table.Entities;
        var transforms = world.Transforms;

        int synced = 0;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType == BodyMotionType.Static || !bodies[i].Body.IsValid)
                continue;
            if (!physics.IsAwake(bodies[i].Body))
                continue;

            int slot = entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = physics.GetPosition(bodies[i].Body);
            transforms.GetRotationRef(slot) = physics.GetRotation(bodies[i].Body);
            transforms.MarkDirty(slot);
            synced++;
        }
        LastSyncedBodyCount = synced;
    }
}
