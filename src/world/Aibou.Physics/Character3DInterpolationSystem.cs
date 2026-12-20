using System.Numerics;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Interpolates virtual character controller transform positions during <see cref="TickPhase.PostPhysics"/> using <see cref="Aibou.Core.Time.SimulationClock.FixedInterpolationAlpha"/>.
/// </summary>
public sealed class Character3DInterpolationSystem : IWorldSystem
{
    /// <inheritdoc />
    public TickPhase Phase => TickPhase.PostPhysics;
    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Read<CharacterController3DData>()
        .Write<Transform3DAccess>();

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(EntityWorld world, float deltaTime)
    {
        float alpha = world.Clock.FixedInterpolationAlpha;
        var table = world.Table<CharacterController3DData>();
        var controllers = table.ReadOnlyValues;
        var entities = table.Entities;
        var transforms = world.Transforms;

        for (int i = 0; i < controllers.Length; i++)
        {
            ref readonly var c = ref controllers[i];
            if (!c.Character.IsValid || c.HasPreviousPose == 0)
            {
                continue;
            }

            int slot = entities[i].SlotIndex;
            transforms.GetPositionRef(slot) = Vector3.Lerp(c.PreviousPosition, c.CurrentPosition, alpha);
            transforms.MarkDirty(slot);
        }
    }
}
