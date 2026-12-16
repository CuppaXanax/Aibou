using System.Numerics;
using Aibou.World;

namespace Aibou.Physics;

/// <summary>
/// Provides entity-owned 3D physics creation and reverse-lookup extension methods for <see cref="Entity"/> and <see cref="EntityWorld"/>.
/// </summary>
public static class Physics3DEntityExtensions
{
    /// <summary>
    /// Creates a 3D rigid body immediately in the world's <see cref="IPhysicsWorld3D"/> using the entity's current world pose and attaches <see cref="RigidBody3DData"/>.
    /// Dynamic and kinematic bodies require root entities (no parent).
    /// </summary>
    public static ref RigidBody3DData AddRigidBody3D(this Entity entity, in RigidBody3DDesc desc)
    {
        if (!entity.IsAlive)
        {
            throw new InvalidOperationException("Cannot add a 3D rigid body to a dead or invalid entity.");
        }

        if (entity.Has<RigidBody3DData>())
        {
            throw new InvalidOperationException($"Entity {entity.Id} already has a RigidBody3DData component.");
        }

        if (desc.MotionType != BodyMotionType.Static && !entity.World.Transforms.IsRoot(entity.Id))
        {
            throw new InvalidOperationException($"Dynamic and kinematic 3D rigid bodies require root entities (entity {entity.Id} has a parent).");
        }

        var physics = Physics3DWorldExtensions.GetRequiredPhysics3D(entity.World);
        Matrix4x4 worldMatrix = entity.WorldMatrix;
        if (!Matrix4x4.Decompose(worldMatrix, out _, out Quaternion worldRot, out Vector3 worldPos))
        {
            worldPos = worldMatrix.Translation;
            worldRot = entity.Rotation;
        }

        var resolvedDesc = desc with
        {
            Position = worldPos,
            Rotation = Quaternion.Normalize(worldRot),
            UserData = entity.Id.RawValue
        };

        PhysicsBodyHandle body = physics.CreateBody(in resolvedDesc);
        entity.Set(new RigidBody3DData(body, desc.MotionType));
        return ref entity.GetRef<RigidBody3DData>();
    }

    /// <summary>
    /// Creates a static 3D triangle-mesh collider immediately in the world's <see cref="IPhysicsWorld3D"/> using the entity's current world pose and attaches <see cref="RigidBody3DData"/>.
    /// </summary>
    public static ref RigidBody3DData AddMeshCollider3D(
        this Entity entity,
        ReadOnlySpan<Vector3> vertices,
        ReadOnlySpan<uint> indices,
        float friction = 0.5f,
        float restitution = 0.1f)
    {
        if (!entity.IsAlive)
        {
            throw new InvalidOperationException("Cannot add a 3D mesh collider to a dead or invalid entity.");
        }

        if (entity.Has<RigidBody3DData>())
        {
            throw new InvalidOperationException($"Entity {entity.Id} already has a RigidBody3DData component.");
        }

        var physics = Physics3DWorldExtensions.GetRequiredPhysics3D(entity.World);
        Matrix4x4 worldMatrix = entity.WorldMatrix;
        if (!Matrix4x4.Decompose(worldMatrix, out _, out Quaternion worldRot, out Vector3 worldPos))
        {
            worldPos = worldMatrix.Translation;
            worldRot = entity.Rotation;
        }

        PhysicsBodyHandle body = physics.CreateTriangleMeshBody(
            vertices,
            indices,
            worldPos,
            Quaternion.Normalize(worldRot),
            friction,
            restitution,
            userData: entity.Id.RawValue);

        entity.Set(new RigidBody3DData(body, BodyMotionType.Static));
        return ref entity.GetRef<RigidBody3DData>();
    }

    /// <summary>
    /// Resolves the live <see cref="EntityId"/> owning the specified 3D physics body via <see cref="IPhysicsWorld3D.GetUserData"/>.
    /// </summary>
    public static bool TryGetEntity(this EntityWorld world, PhysicsBodyHandle body, out EntityId id)
    {
        if (!body.IsValid || !Physics3DWorldExtensions.TryGetPhysics3D(world, out var physics) || physics is null)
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
