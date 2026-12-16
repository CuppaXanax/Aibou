using System.Runtime.CompilerServices;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Provides extension methods for binding an <see cref="IPhysicsWorld2D"/> instance to an <see cref="EntityWorld"/> with entity-owned body lifetimes.
/// </summary>
public static class Physics2DWorldExtensions
{
    private static readonly ConditionalWeakTable<EntityWorld, IPhysicsWorld2D> _worldPhysics = new();

    internal static bool TryGetPhysics2D(EntityWorld world, out IPhysicsWorld2D? physics)
    {
        if (_worldPhysics.TryGetValue(world, out physics))
        {
            return true;
        }

        physics = world.Services?.GetService<IPhysicsWorld2D>();
        return physics is not null;
    }

    internal static IPhysicsWorld2D GetRequiredPhysics2D(EntityWorld world)
    {
        if (TryGetPhysics2D(world, out var physics) && physics is not null)
        {
            return physics;
        }

        throw new InvalidOperationException("No IPhysicsWorld2D is bound to this World. Call world.UsePhysics2D(physics) or register IPhysicsWorld2D in services.");
    }

    /// <summary>
    /// Registers 2D physics synchronization, trigger signal dispatch, and automatic entity-owned body cleanup on the specified <see cref="EntityWorld"/>.
    /// </summary>
    public static void UsePhysics2D(this EntityWorld world, IPhysicsWorld2D physics)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(physics);

        _worldPhysics.AddOrUpdate(world, physics);

        var rbTable = world.Table<RigidBody2DData>();
        rbTable.Removed = (EntityId _, ref RigidBody2DData data) =>
        {
            if (data.Body.IsValid)
            {
                physics.DestroyBody(data.Body);
                data.Body = PhysicsBodyHandle.Invalid;
            }
        };

        world.AddSystem(new Physics2DSyncSystem(physics));
        world.AddSystem(new Physics2DTriggerSystem(physics));
        world.OnReset += physics.DrainContactEvents;
    }
}
