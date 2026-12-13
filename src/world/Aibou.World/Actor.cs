using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Provides an optional object-oriented gameplay facade bound to an <see cref="Aibou.World.Entity"/>.
/// All transform and component state is stored in the owning <see cref="EntityWorld"/>; this type holds no duplicate spatial data.
/// </summary>
public class Actor
{
    private Entity _entity;

    /// <summary>The entity.</summary>
    public Entity Entity
    {
        get => _entity;
        internal set => _entity = value;
    }
    /// <summary>Gets the ID.</summary>
    public EntityId Id => _entity.Id;
    /// <summary>Gets the world.</summary>
    public EntityWorld World => _entity.World;
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Gets the is alive.</summary>
    public bool IsAlive => _entity.IsAlive;

    /// <summary>Initializes a new instance of <see cref="Actor"/>.</summary>
    protected internal Actor() { }

    /// <summary>The position.</summary>
    public Vector3 Position
    {
        get => _entity.Position;
        set => _entity.Position = value;
    }

    /// <summary>The rotation.</summary>
    public Quaternion Rotation
    {
        get => _entity.Rotation;
        set => _entity.Rotation = value;
    }

    /// <summary>The scale.</summary>
    public Vector3 Scale
    {
        get => _entity.Scale;
        set => _entity.Scale = value;
    }

    /// <summary>Gets the world matrix.</summary>
    public Matrix4x4 WorldMatrix => _entity.WorldMatrix;

    /// <summary>The position 2D.</summary>
    public Vector2 Position2D
    {
        get => _entity.Position2D;
        set => _entity.Position2D = value;
    }

    /// <summary>The rotation 2D.</summary>
    public float Rotation2D
    {
        get => _entity.Rotation2D;
        set => _entity.Rotation2D = value;
    }

    /// <summary>The scale 2D.</summary>
    public Vector2 Scale2D
    {
        get => _entity.Scale2D;
        set => _entity.Scale2D = value;
    }

    /// <summary>The depth 2D.</summary>
    public float Depth2D
    {
        get => _entity.Depth2D;
        set => _entity.Depth2D = value;
    }

    /// <summary>The transform 2D.</summary>
    public Transform2D Transform2D
    {
        get => _entity.Transform2D;
        set => _entity.Transform2D = value;
    }

    /// <summary>Gets the world matrix 2D.</summary>
    public Matrix3x2 WorldMatrix2D => _entity.WorldMatrix2D;

    /// <summary>Sets the parent.</summary>
    public void SetParent(Actor? parent) => _entity.SetParent(parent is not null ? parent.Entity : default);
    /// <summary>Sets the parent.</summary>
    public void SetParent(Entity parent) => _entity.SetParent(parent);

    /// <summary>Performs the set operation.</summary>
    public void Set<T>(in T value) where T : unmanaged => _entity.Set(value);
    /// <summary>Performs the has operation.</summary>
    public bool Has<T>() where T : unmanaged => _entity.Has<T>();
    /// <summary>Gets the ref.</summary>
    public ref T GetRef<T>() where T : unmanaged => ref _entity.GetRef<T>();
    /// <summary>Performs the remove operation.</summary>
    public bool Remove<T>() where T : unmanaged => _entity.Remove<T>();

    /// <summary>Performs the destroy operation.</summary>
    public void Destroy() => _entity.Destroy();

    /// <summary>Performs the on spawn operation.</summary>
    public virtual void OnSpawn() { }
    /// <summary>Performs the on tick operation.</summary>
    public virtual void OnTick(float deltaTime) { }
    /// <summary>Performs the on fixed tick operation.</summary>
    public virtual void OnFixedTick(float fixedDeltaTime) { }
    /// <summary>Performs the on signal operation.</summary>
    public virtual void OnSignal(in Signal signal) { }
    /// <summary>Performs the on destroy operation.</summary>
    public virtual void OnDestroy() { }
}
