using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Updates virtual character controllers during <see cref="TickPhase.FixedPhysics"/> before rigid-body stepping and records previous/current positions for interpolation.
/// </summary>
public sealed class Character3DSystem(IPhysicsWorld3D physics) : IWorldSystem
{
    /// <inheritdoc />
    public TickPhase Phase => TickPhase.FixedPhysics;
    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Write<IPhysicsWorld3D>()
        .Write<CharacterController3DData>()
        .Write<RigidBody3DData>()
        .Write<Transform3DAccess>();

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(EntityWorld world, float deltaTime)
    {
        var table = world.Table<CharacterController3DData>();
        var controllers = table.Values;
        var entities = table.Entities;
        var transforms = world.Transforms;

        for (int i = 0; i < controllers.Length; i++)
        {
            ref var c = ref controllers[i];
            if (!c.Character.IsValid)
            {
                continue;
            }

            if (c.HasPreviousPose == 0)
            {
                c.CurrentPosition = physics.GetCharacterPosition(c.Character);
                c.PreviousPosition = c.CurrentPosition;
                c.HasPreviousPose = 1;
            }
            else
            {
                c.PreviousPosition = c.CurrentPosition;
            }

            physics.UpdateCharacter(c.Character, deltaTime, c.DesiredVelocity);
            c.CurrentPosition = physics.GetCharacterPosition(c.Character);
            c.GroundState = physics.GetGroundState(c.Character);

            int slot = entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = c.CurrentPosition;
            transforms.MarkDirty(slot);
        }
    }
}
