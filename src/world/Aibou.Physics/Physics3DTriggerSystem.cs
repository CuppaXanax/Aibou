using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Drains sensor contact events from <see cref="IPhysicsWorld3D"/> and emits <see cref="TriggerEnter"/> and <see cref="TriggerExit"/> signals onto <see cref="EntityWorld.Signals"/>.
/// </summary>
public sealed class Physics3DTriggerSystem(IPhysicsWorld3D physics) : IWorldSystem
{
    /// <summary>
    /// Signal identifier emitted when a body or character enters a sensor volume.
    /// </summary>
    public static readonly SignalId TriggerEnter = SignalId.From("TriggerEnter");

    /// <summary>
    /// Signal identifier emitted when a body or character exits a sensor volume or is destroyed while overlapping.
    /// </summary>
    public static readonly SignalId TriggerExit = SignalId.From("TriggerExit");

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.PostPhysics;
    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<RigidBody3DData>().Write<IPhysicsWorld3D>();

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(EntityWorld world, float deltaTime)
    {
        var signals = world.Signals;
        while (physics.TryDequeueContactEvent(out var evt))
        {
            if (!evt.IsSensor)
            {
                continue;
            }

            SignalId sigId = evt.Type == ContactEventType.Added ? TriggerEnter : TriggerExit;
            float value = evt.Type == ContactEventType.Added ? 1f : 0f;

            if (TryResolveEntity(world, physics, evt.BodyA, out var entityA))
            {
                signals.Emit(new Signal(entityA, EntityId.Invalid, sigId, value));
            }
            if (TryResolveEntity(world, physics, evt.BodyB, out var entityB) && entityB != entityA)
            {
                signals.Emit(new Signal(entityB, EntityId.Invalid, sigId, value));
            }
        }
    }

    private static bool TryResolveEntity(EntityWorld world, IPhysicsWorld3D physics, PhysicsBodyHandle body, out EntityId id)
    {
        if (!body.IsValid)
        {
            id = EntityId.Invalid;
            return false;
        }

        ulong raw = physics.GetUserData(body);
        if (raw == 0 || raw > uint.MaxValue)
        {
            id = EntityId.Invalid;
            return false;
        }

        EntityId candidate = EntityId.FromRawValue((uint)raw);
        if (world.IsAlive(candidate))
        {
            id = candidate;
            return true;
        }

        id = EntityId.Invalid;
        return false;
    }
}
