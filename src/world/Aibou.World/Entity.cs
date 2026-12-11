using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides a lightweight, non-allocating handle to an entity within a <see cref="EntityWorld"/>.
/// Exposes transform properties and unmanaged component table access for the referenced <see cref="EntityId"/>.
/// </summary>
public readonly struct Entity : IEquatable<Entity>
{
    public EntityWorld World { get; }
    public EntityId Id { get; }

    internal Entity(EntityWorld world, EntityId id)
    {
        World = world;
        Id = id;
    }

    public bool IsAlive => World is not null && World.IsAlive(Id);

    public Vector3 Position
    {
        get => World.Transforms.GetPositionRef(Id.SlotIndex);
        set
        {
            World.Transforms.GetPositionRef(Id.SlotIndex) = value;
            World.Transforms.MarkDirty(Id.SlotIndex);
        }
    }

    public Quaternion Rotation
    {
        get => World.Transforms.GetRotationRef(Id.SlotIndex);
        set
        {
            World.Transforms.GetRotationRef(Id.SlotIndex) = value;
            World.Transforms.MarkDirty(Id.SlotIndex);
        }
    }

    public Vector3 Scale
    {
        get => World.Transforms.GetScaleRef(Id.SlotIndex);
        set
        {
            World.Transforms.GetScaleRef(Id.SlotIndex) = value;
            World.Transforms.MarkDirty(Id.SlotIndex);
        }
    }

    public Matrix4x4 WorldMatrix => World.Transforms.GetWorldMatrix(Id.SlotIndex);

    public Vector2 Position2D
    {
        get => World.Transforms2D.GetPositionRef(Id.SlotIndex);
        set => World.Transforms2D.GetPositionRef(Id.SlotIndex) = value;
    }

    public float Rotation2D
    {
        get => World.Transforms2D.GetRotationRef(Id.SlotIndex);
        set => World.Transforms2D.GetRotationRef(Id.SlotIndex) = value;
    }

    public Vector2 Scale2D
    {
        get => World.Transforms2D.GetScaleRef(Id.SlotIndex);
        set => World.Transforms2D.GetScaleRef(Id.SlotIndex) = value;
    }

    public float Depth2D
    {
        get => World.Transforms2D.GetDepthRef(Id.SlotIndex);
        set => World.Transforms2D.GetDepthRef(Id.SlotIndex) = value;
    }

    public Transform2D Transform2D
    {
        get => World.Transforms2D.GetTransform(Id.SlotIndex);
        set => World.Transforms2D.SetTransform(Id.SlotIndex, value);
    }

    public Matrix3x2 WorldMatrix2D => World.Transforms2D.GetWorldMatrix(Id.SlotIndex);

    public void SetParent(Entity parent) => World.SetParent(Id, parent.IsAlive ? parent.Id : EntityId.Invalid);
    public void ClearParent() => World.SetParent(Id, EntityId.Invalid);

    public void Set<T>(in T value) where T : unmanaged => World.Table<T>().Set(Id, value);
    public bool Has<T>() where T : unmanaged => World.Table<T>().Has(Id);
    public ref T GetRef<T>() where T : unmanaged => ref World.Table<T>().GetRef(Id);
    public bool Remove<T>() where T : unmanaged => World.Table<T>().Remove(Id);

    public void Destroy() => World?.Despawn(Id);

    public bool Equals(Entity other) => ReferenceEquals(World, other.World) && Id == other.Id;
    public override bool Equals(object? obj) => obj is Entity other && Equals(other);
    public override int GetHashCode() => Id.GetHashCode();
    public static bool operator ==(Entity a, Entity b) => a.Equals(b);
    public static bool operator !=(Entity a, Entity b) => !a.Equals(b);
}
