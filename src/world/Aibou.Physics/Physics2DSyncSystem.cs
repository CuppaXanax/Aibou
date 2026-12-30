using System.Numerics;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Advances <see cref="IPhysicsWorld2D"/> during <see cref="TickPhase.FixedPhysics"/>, drives kinematic bodies from <see cref="Transform2DStorage"/>, and synchronizes dynamic 2D body transforms back.
/// </summary>
public sealed class Physics2DSyncSystem(IPhysicsWorld2D physics) : IWorldSystem
{
    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;
    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Write<IPhysicsWorld2D>()
        .Read<RigidBody2DData>()
        .Write<Transform2DAccess>();

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(EntityWorld world, float deltaTime)
    {
        var table = world.Table<RigidBody2DData>();
        var bodies = table.ReadOnlyValues;
        var entities = table.Entities;

        if (world.HasTransforms2D)
        {
            var transforms2D = world.Transforms2D;

            // Drive kinematic 2D bodies from ECS transforms into physics before stepping.
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i].MotionType != BodyMotionType.Kinematic || !bodies[i].Body.IsValid)
                {
                    continue;
                }

                int slot = entities[i].SlotIndex;
                physics.MoveKinematic(
                    bodies[i].Body,
                    transforms2D.GetPositionRef(slot),
                    transforms2D.GetRotationRef(slot),
                    deltaTime);
            }

            physics.Step(deltaTime);

            // Synchronize dynamic 2D bodies directly into Transform2DStorage without touching any 3D Z axis.
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i].MotionType != BodyMotionType.Dynamic || !bodies[i].Body.IsValid)
                {
                    continue;
                }

                int slot = entities[i].SlotIndex;
                transforms2D.GetPositionRef(slot) = physics.GetPosition(bodies[i].Body);
                transforms2D.GetRotationRef(slot) = physics.GetAngle(bodies[i].Body);
                transforms2D.MarkDirty(slot);
            }
            return;
        }

        physics.Step(deltaTime);

        if (!world.HasTransforms3D)
        {
            return;
        }

        var transforms = world.Transforms;
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i].MotionType == BodyMotionType.Static || !bodies[i].Body.IsValid)
            {
                continue;
            }

            int slot = entities[i].SlotIndex;
            Vector2 pos = physics.GetPosition(bodies[i].Body);
            float angle = physics.GetAngle(bodies[i].Body);
            transforms.GetPositionRef(slot) = new Vector3(pos.X, pos.Y, transforms.GetPositionRef(slot).Z);
            transforms.GetRotationRef(slot) = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
            transforms.MarkDirty(slot);
        }
    }
}
