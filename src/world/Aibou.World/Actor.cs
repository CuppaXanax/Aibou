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
    /// <summary>Gets the world that owns this actor's entity.</summary>
    public EntityWorld World => _entity.World;
    /// <summary>Gets or sets this actor's name, also used as its entity's registered name.</summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>Gets whether this actor's entity is still live in its world.</summary>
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

    /// <summary>Sets the component value for this entity.</summary>
    public void Set<T>(in T value) where T : unmanaged => _entity.Set(value);
    /// <summary>Reports whether this entity has the requested component.</summary>
    public bool Has<T>() where T : unmanaged => _entity.Has<T>();
    /// <summary>Returns a mutable reference to this actor entity's component value; throws <see cref="InvalidOperationException"/> if the component is absent.</summary>
    public ref T GetRef<T>() where T : unmanaged => ref _entity.GetRef<T>();
    /// <summary>Removes this entity's component of the requested type, if present.</summary>
    public bool Remove<T>() where T : unmanaged => _entity.Remove<T>();

    /// <summary>Queues this actor's entity for destruction at the world's next safe mutation boundary.</summary>
    public void Destroy() => _entity.Destroy();

    /// <summary>Runs this actor's callback after its entity has been created.</summary>
    public virtual void OnSpawn() { }
    /// <summary>Updates this actor during the current world tick.</summary>
    public virtual void OnTick(float deltaTime) { }
    /// <summary>Updates this actor once for the current fixed simulation step.</summary>
    public virtual void OnFixedTick(float fixedDeltaTime) { }
    /// <summary>Receives a signal delivered to this actor.</summary>
    public virtual void OnSignal(in Signal signal) { }
    /// <summary>Runs this actor's destruction callback before its entity is retired.</summary>
    public virtual void OnDestroy() { }
}
