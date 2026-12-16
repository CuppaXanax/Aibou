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

    /// <summary>The position.</summary>
    public Vector3 Position
    {
        get => World.Transforms.GetPositionRef(Id.SlotIndex);
        set
        {
            World.Transforms.GetPositionRef(Id.SlotIndex) = value;
            World.Transforms.MarkDirty(Id.SlotIndex);
        }
    }

    /// <summary>The rotation.</summary>
    public Quaternion Rotation
    {
        get => World.Transforms.GetRotationRef(Id.SlotIndex);
        set
        {
            World.Transforms.GetRotationRef(Id.SlotIndex) = value;
            World.Transforms.MarkDirty(Id.SlotIndex);
        }
    }

    /// <summary>The scale.</summary>
    public Vector3 Scale
    {
        get => World.Transforms.GetScaleRef(Id.SlotIndex);
        set
        {
            World.Transforms.GetScaleRef(Id.SlotIndex) = value;
            World.Transforms.MarkDirty(Id.SlotIndex);
        }
    }

    /// <summary>Gets the world matrix.</summary>
    public Matrix4x4 WorldMatrix => World.Transforms.GetWorldMatrix(Id.SlotIndex);

    /// <summary>The position 2D.</summary>
    public Vector2 Position2D
    {
        get => World.Transforms2D.GetPositionRef(Id.SlotIndex);
        set => World.Transforms2D.GetPositionRef(Id.SlotIndex) = value;
    }

    /// <summary>The rotation 2D.</summary>
    public float Rotation2D
    {
        get => World.Transforms2D.GetRotationRef(Id.SlotIndex);
        set => World.Transforms2D.GetRotationRef(Id.SlotIndex) = value;
    }

    /// <summary>The scale 2D.</summary>
    public Vector2 Scale2D
    {
        get => World.Transforms2D.GetScaleRef(Id.SlotIndex);
        set => World.Transforms2D.GetScaleRef(Id.SlotIndex) = value;
    }

    /// <summary>The depth 2D.</summary>
    public float Depth2D
    {
        get => World.Transforms2D.GetDepthRef(Id.SlotIndex);
        set => World.Transforms2D.GetDepthRef(Id.SlotIndex) = value;
    }

    /// <summary>The transform 2D.</summary>
    public Transform2D Transform2D
    {
        get => World.Transforms2D.GetTransform(Id.SlotIndex);
        set => World.Transforms2D.SetTransform(Id.SlotIndex, value);
    }

    /// <summary>Gets the world matrix 2D.</summary>
    public Matrix3x2 WorldMatrix2D => World.Transforms2D.GetWorldMatrix(Id.SlotIndex);

    /// <summary>Sets the parent.</summary>
    public void SetParent(Entity parent) => World.SetParent(Id, parent.IsAlive ? parent.Id : EntityId.Invalid);
    /// <summary>Clears parent.</summary>
    public void ClearParent() => World.SetParent(Id, EntityId.Invalid);

    /// <summary>Sets the component value for this entity.</summary>
    public void Set<T>(in T value) where T : unmanaged => World.Table<T>().Set(Id, value);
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
