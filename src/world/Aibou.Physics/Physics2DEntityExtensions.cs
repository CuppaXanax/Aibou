using System.Numerics;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Provides entity-owned 2D physics creation and reverse-lookup extension methods for <see cref="Entity"/> and <see cref="EntityWorld"/>.
/// </summary>
public static class Physics2DEntityExtensions
{
    /// <summary>
    /// Creates a 2D rigid body immediately in the world's <see cref="IPhysicsWorld2D"/> using the entity's current world pose and attaches <see cref="RigidBody2DData"/>.
    /// Dynamic and kinematic bodies require root entities (no parent).
    /// </summary>
    public static ref RigidBody2DData AddRigidBody2D(this Entity entity, in RigidBody2DDesc desc)
    {
        if (!entity.IsAlive)
        {
            throw new InvalidOperationException("Cannot add a 2D rigid body to a dead or invalid entity.");
        }

        if (entity.Has<RigidBody2DData>())
        {
            throw new InvalidOperationException($"Entity {entity.Id} already has a RigidBody2DData component.");
        }

        Vector2 worldPos;
        float worldAngle;
        if (entity.World.HasTransforms2D)
        {
            if (desc.MotionType != BodyMotionType.Static && !entity.World.Transforms2D.IsRoot(entity.Id))
            {
                throw new InvalidOperationException($"Dynamic and kinematic 2D rigid bodies require root entities (entity {entity.Id} has a parent).");
            }

            Matrix3x2 worldMatrix = entity.WorldMatrix2D;
            worldPos = worldMatrix.Translation;
            worldAngle = MathF.Atan2(worldMatrix.M12, worldMatrix.M11);
        }
        else if (entity.World.HasTransforms3D)
        {
            if (desc.MotionType != BodyMotionType.Static && !entity.World.Transforms.IsRoot(entity.Id))
            {
                throw new InvalidOperationException($"Dynamic and kinematic 2D rigid bodies require root entities (entity {entity.Id} has a parent).");
            }

            Vector3 p3 = entity.Position;
            worldPos = new Vector2(p3.X, p3.Y);
            worldAngle = desc.AngleRadians;
        }
        else
        {
            worldPos = desc.Position;
            worldAngle = desc.AngleRadians;
        }

        var physics = Physics2DWorldExtensions.GetRequiredPhysics2D(entity.World);
        var resolvedDesc = desc with
        {
            Position = worldPos,
            AngleRadians = worldAngle,
            UserData = entity.Id.RawValue
        };

        PhysicsBodyHandle body = physics.CreateBody(in resolvedDesc);
        entity.Set(new RigidBody2DData(body, desc.MotionType));
        return ref entity.GetRef<RigidBody2DData>();
    }

    /// <summary>
    /// Resolves the live <see cref="EntityId"/> owning the specified 2D physics body via <see cref="IPhysicsWorld2D.GetUserData"/>.
    /// </summary>
    public static bool TryGetEntity2D(this EntityWorld world, PhysicsBodyHandle body, out EntityId id)
    {
        if (!body.IsValid || !Physics2DWorldExtensions.TryGetPhysics2D(world, out var physics) || physics is null)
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
