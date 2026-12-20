using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides a lightweight, non-allocating handle to an entity within a <see cref="EntityWorld"/>.
/// Exposes transform properties and unmanaged component table access for the referenced <see cref="EntityId"/>.
/// </summary>
public readonly struct Entity : IEquatable<Entity>
{
    /// <summary>Gets the world that owns this entity and its component tables.</summary>
    public EntityWorld World { get; }
    /// <summary>Gets the ID.</summary>
    public EntityId Id { get; }

    internal Entity(EntityWorld world, EntityId id)
    {
        World = world;
        Id = id;
    }

    /// <summary>Gets whether this identifier still refers to a live entity in its world.</summary>
    public bool IsAlive => World is not null && World.IsAlive(Id);

    private EntityWorld LiveWorld => IsAlive ? World : throw new InvalidOperationException($"Entity {Id} is not live.");

    /// <summary>The position.</summary>
    public Vector3 Position
    {
        get => LiveWorld.Transforms.GetPositionRef(Id.SlotIndex);
        set
        {
            var transforms = LiveWorld.Transforms;
            transforms.GetPositionRef(Id.SlotIndex) = value;
            transforms.MarkDirty(Id.SlotIndex);
        }
    }

    /// <summary>The rotation.</summary>
    public Quaternion Rotation
    {
        get => LiveWorld.Transforms.GetRotationRef(Id.SlotIndex);
        set
        {
            var transforms = LiveWorld.Transforms;
            transforms.GetRotationRef(Id.SlotIndex) = value;
            transforms.MarkDirty(Id.SlotIndex);
        }
    }

    /// <summary>The scale.</summary>
    public Vector3 Scale
    {
        get => LiveWorld.Transforms.GetScaleRef(Id.SlotIndex);
        set
        {
            var transforms = LiveWorld.Transforms;
            transforms.GetScaleRef(Id.SlotIndex) = value;
            transforms.MarkDirty(Id.SlotIndex);
        }
    }

    /// <summary>Gets the world matrix.</summary>
    public Matrix4x4 WorldMatrix => LiveWorld.Transforms.GetWorldMatrix(Id.SlotIndex);

    /// <summary>The position 2D.</summary>
    public Vector2 Position2D
    {
        get => LiveWorld.Transforms2D.GetPositionRef(Id.SlotIndex);
        set => LiveWorld.Transforms2D.GetPositionRef(Id.SlotIndex) = value;
    }

    /// <summary>The rotation 2D.</summary>
    public float Rotation2D
    {
        get => LiveWorld.Transforms2D.GetRotationRef(Id.SlotIndex);
        set => LiveWorld.Transforms2D.GetRotationRef(Id.SlotIndex) = value;
    }

    /// <summary>The scale 2D.</summary>
    public Vector2 Scale2D
    {
        get => LiveWorld.Transforms2D.GetScaleRef(Id.SlotIndex);
        set => LiveWorld.Transforms2D.GetScaleRef(Id.SlotIndex) = value;
    }

    /// <summary>The depth 2D.</summary>
    public float Depth2D
    {
        get => LiveWorld.Transforms2D.GetDepthRef(Id.SlotIndex);
        set => LiveWorld.Transforms2D.GetDepthRef(Id.SlotIndex) = value;
    }

    /// <summary>The transform 2D.</summary>
    public Transform2D Transform2D
    {
        get => LiveWorld.Transforms2D.GetTransform(Id.SlotIndex);
        set => LiveWorld.Transforms2D.SetTransform(Id.SlotIndex, value);
    }

    /// <summary>Gets the world matrix 2D.</summary>
    public Matrix3x2 WorldMatrix2D => LiveWorld.Transforms2D.GetWorldMatrix(Id.SlotIndex);

    /// <summary>Sets a live parent in this world. A default handle is equivalent to <see cref="ClearParent"/>.</summary>
    public void SetParent(Entity parent)
    {
        if (parent.World is not null && !ReferenceEquals(World, parent.World))
        {
            throw new InvalidOperationException("Parent and child must belong to the same world.");
        }
        LiveWorld.SetParent(Id, parent.Id);
    }
    /// <summary>Clears parent.</summary>
    public void ClearParent() => LiveWorld.SetParent(Id, EntityId.Invalid);

    /// <summary>Sets the component value for this entity.</summary>
    public void Set<T>(in T value) where T : unmanaged => LiveWorld.Table<T>().Set(Id, value);
    /// <summary>Reports whether this entity has the requested component.</summary>
    public bool Has<T>() where T : unmanaged => World.Table<T>().Has(Id);
    /// <summary>Returns a mutable reference to this entity's component value; throws <see cref="InvalidOperationException"/> if the component is absent.</summary>
    public ref T GetRef<T>() where T : unmanaged => ref World.Table<T>().GetRef(Id);
    /// <summary>Removes this entity's component of the requested type, if present.</summary>
    public bool Remove<T>() where T : unmanaged => World.Table<T>().Remove(Id);

    /// <summary>Queues this entity for destruction at the world's next safe mutation boundary.</summary>
    [Aibou.Core.Diagnostics.WorldMutation]
    public void Destroy() => World?.Despawn(Id);

    /// <summary>Determines whether the specified value is equal to this instance.</summary>
    public bool Equals(Entity other) => ReferenceEquals(World, other.World) && Id == other.Id;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Entity other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => Id.GetHashCode();
    /// <summary>Determines whether two instances are equal.</summary>
    public static bool operator ==(Entity a, Entity b) => a.Equals(b);
    /// <summary>Determines whether two instances are not equal.</summary>
    public static bool operator !=(Entity a, Entity b) => !a.Equals(b);
}
