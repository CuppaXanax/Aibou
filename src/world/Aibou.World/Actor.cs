using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides an optional object-oriented gameplay facade bound to an <see cref="EntityWorld.Entity"/>.
/// All transform and component state is stored in the owning <see cref="EntityWorld"/>; this type holds no duplicate spatial data.
/// </summary>
public class Actor
{
    private Entity _entity;

    public Entity Entity
    {
        get => _entity;
        internal set => _entity = value;
    }
    public EntityId Id => _entity.Id;
    public EntityWorld World => _entity.World;
    public string Name { get; set; } = string.Empty;
    public bool IsAlive => _entity.IsAlive;

    protected internal Actor() { }

    public Vector3 Position
    {
        get => _entity.Position;
        set => _entity.Position = value;
    }

    public Quaternion Rotation
    {
        get => _entity.Rotation;
        set => _entity.Rotation = value;
    }

    public Vector3 Scale
    {
        get => _entity.Scale;
        set => _entity.Scale = value;
    }

    public Matrix4x4 WorldMatrix => _entity.WorldMatrix;

    public Vector2 Position2D
    {
        get => _entity.Position2D;
        set => _entity.Position2D = value;
    }

    public float Rotation2D
    {
        get => _entity.Rotation2D;
        set => _entity.Rotation2D = value;
    }

    public Vector2 Scale2D
    {
        get => _entity.Scale2D;
        set => _entity.Scale2D = value;
    }

    public float Depth2D
    {
        get => _entity.Depth2D;
        set => _entity.Depth2D = value;
    }

    public Transform2D Transform2D
    {
        get => _entity.Transform2D;
        set => _entity.Transform2D = value;
    }

    public Matrix3x2 WorldMatrix2D => _entity.WorldMatrix2D;

    public void SetParent(Actor? parent) => _entity.SetParent(parent is not null ? parent.Entity : default);
    public void SetParent(Entity parent) => _entity.SetParent(parent);

    public void Set<T>(in T value) where T : unmanaged => _entity.Set(value);
    public bool Has<T>() where T : unmanaged => _entity.Has<T>();
    public ref T GetRef<T>() where T : unmanaged => ref _entity.GetRef<T>();
    public bool Remove<T>() where T : unmanaged => _entity.Remove<T>();

    public void Destroy() => _entity.Destroy();

    public virtual void OnSpawn() { }
    public virtual void OnTick(float deltaTime) { }
    public virtual void OnFixedTick(float fixedDeltaTime) { }
    public virtual void OnSignal(in Signal signal) { }
    public virtual void OnDestroy() { }
}
