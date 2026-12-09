using System.Numerics;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Advances <see cref="IPhysicsWorld2D"/> during <see cref="TickPhase.FixedPhysics"/> and synchronizes dynamic 2D body transforms into <see cref="TransformStorage"/>.
/// </summary>
public sealed class Physics2DSyncSystem(IPhysicsWorld2D physics) : IWorldSystem
{
    public TickPhase Phase => TickPhase.FixedPhysics;
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<RigidBody2DData>();

    public void Execute(Aibou.World.World world, float deltaTime)
    {
        physics.Step(deltaTime);

        var table = world.Table<RigidBody2DData>();
        var bodies = table.Values;
        var entities = table.Entities;
        var transforms = world.Transforms;

        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType == BodyMotionType.Static || !bodies[i].Body.IsValid)
                continue;

            int slot = entities[i].SlotIndex;
            Vector2 pos = physics.GetPosition(bodies[i].Body);
            float angle = physics.GetAngle(bodies[i].Body);
            transforms.GetPositionRef(slot) = new Vector3(pos.X, pos.Y, transforms.GetPositionRef(slot).Z);
            transforms.GetRotationRef(slot) = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
            transforms.MarkDirty(slot);
        }
    }
}
