using System.Numerics;

namespace Aibou.World;

/// <summary>
/// Provides a lightweight, non-allocating handle to an entity within a <see cref="World"/>.
/// Exposes transform properties, unmanaged component table access, and managed behavior attachment for the referenced <see cref="EntityId"/>.
/// </summary>
public readonly struct Entity : IEquatable<Entity>
{
    public World World { get; }
    public EntityId Id { get; }

    internal Entity(World world, EntityId id)
    {
        World = world;
        Id = id;
    }

    public bool IsAlive => World is not null && World.IsAlive(Id);

    public Vector3 Position
    {
        get => World.Transforms.GetNodeRef(Id).Local.Position;
        set
        {
            ref var n = ref World.Transforms.GetNodeRef(Id);
            n.Local.Position = value;
            n.Dirty = true;
        }
    }

    public Quaternion Rotation
    {
        get => World.Transforms.GetNodeRef(Id).Local.Rotation;
        set
        {
            ref var n = ref World.Transforms.GetNodeRef(Id);
            n.Local.Rotation = value;
            n.Dirty = true;
        }
    }

    public Vector3 Scale
    {
        get => World.Transforms.GetNodeRef(Id).Local.Scale;
        set
        {
            ref var n = ref World.Transforms.GetNodeRef(Id);
            n.Local.Scale = value;
            n.Dirty = true;
        }
    }

    public Matrix4x4 WorldMatrix => World.Transforms.GetNodeRef(Id).WorldMatrix;

    public void SetParent(Entity parent) => World.Transforms.SetParent(Id, parent.IsAlive ? parent.Id : EntityId.Invalid);
    public void ClearParent() => World.Transforms.SetParent(Id, EntityId.Invalid);

    // Unmanaged sparse-set component access
    public void Set<T>(in T value) where T : unmanaged => World.Table<T>().Set(Id, value);
    public bool Has<T>() where T : unmanaged => World.Table<T>().Has(Id);
    public ref T GetRef<T>() where T : unmanaged => ref World.Table<T>().GetRef(Id);
    public bool Remove<T>() where T : unmanaged => World.Table<T>().Remove(Id);

    // Managed behavior attachments
    public T AddBehavior<T>() where T : class, IEntityBehavior, new() => World.AddBehavior<T>(Id);
    public T AddBehavior<T>(T behavior) where T : class, IEntityBehavior => World.AddBehavior(Id, behavior);
    public T? GetBehavior<T>() where T : class, IEntityBehavior => World.GetBehavior<T>(Id);

    public void Destroy() => World?.Despawn(Id);

    public bool Equals(Entity other) => ReferenceEquals(World, other.World) && Id == other.Id;
    public override bool Equals(object? obj) => obj is Entity other && Equals(other);
    public override int GetHashCode() => Id.GetHashCode();
    public static bool operator ==(Entity a, Entity b) => a.Equals(b);
    public static bool operator !=(Entity a, Entity b) => !a.Equals(b);
}
