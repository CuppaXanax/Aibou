using System.Runtime.CompilerServices;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Provides extension methods for binding an <see cref="IPhysicsWorld3D"/> instance to a <see cref="EntityWorld"/> with entity-owned body and character lifetimes.
/// </summary>
public static class Physics3DWorldExtensions
{
    private static readonly ConditionalWeakTable<EntityWorld, IPhysicsWorld3D> _worldPhysics = new();

    internal static bool TryGetPhysics3D(EntityWorld world, out IPhysicsWorld3D? physics)
    {
        if (_worldPhysics.TryGetValue(world, out physics))
        {
            return true;
        }

        physics = world.Services?.GetService<IPhysicsWorld3D>();
        return physics is not null;
    }

    internal static IPhysicsWorld3D GetRequiredPhysics3D(EntityWorld world)
    {
        if (TryGetPhysics3D(world, out var physics) && physics is not null)
        {
            return physics;
        }

        throw new InvalidOperationException("No IPhysicsWorld3D is bound to this World. Call world.UsePhysics3D(physics) or register IPhysicsWorld3D in services.");
    }

    /// <summary>
    /// Registers 3D physics synchronization, character controller, interpolation, trigger signal dispatch, and automatic entity-owned body/character cleanup on the specified <see cref="EntityWorld"/>.
    /// </summary>
    public static void UsePhysics3D(this EntityWorld world, IPhysicsWorld3D physics)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(physics);

        _worldPhysics.AddOrUpdate(world, physics);

        // Pre-create physics component tables and bind entity-owned destruction hooks.
        var rbTable = world.Table<RigidBody3DData>();
        rbTable.Removed = (EntityId _, ref RigidBody3DData data) =>
        {
            if (data.Body.IsValid)
            {
                physics.DestroyBody(data.Body);
                data.Body = PhysicsBodyHandle.Invalid;
            }
        };

        var charTable = world.Table<CharacterController3DData>();
        charTable.Removed = (EntityId _, ref CharacterController3DData data) =>
        {
            if (data.Character.IsValid)
            {
                physics.DestroyCharacter(data.Character);
                data.Character = PhysicsCharacterHandle.Invalid;
            }
        };

        world.AddSystem(new Character3DSystem(physics));
        world.AddSystem(new Physics3DSyncSystem(physics));
        world.AddSystem(new Character3DInterpolationSystem());
        world.AddSystem(new Physics3DTriggerSystem(physics));
        world.OnReset += physics.DrainContactEvents;
    }
}
