using System.Numerics;

namespace Aibou.World;

/// <summary>
/// Optional UE5/Unity-style ergonomic Actor facade over a kernel Entity (Gear 2).
/// Holds zero duplicated transform state — all spatial & component data lives in World's
/// contiguous TransformStorage and ComponentTable&lt;T&gt; stores.
/// </summary>
public class Actor : IEntityBehavior
{
    private Entity _entity;

    public Entity Entity
    {
        get => _entity;
        set => _entity = value;
    }
    public EntityId Id => _entity.Id;
    public World World => _entity.World;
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

    public Matrix4x4 WorldMatrix => Entity.WorldMatrix;

    public void SetParent(Actor? parent) => Entity.SetParent(parent is not null ? parent.Entity : default);
    public void SetParent(Entity parent) => Entity.SetParent(parent);

    public T AddComponent<T>() where T : class, IEntityBehavior, new() => Entity.AddBehavior<T>();
    public T AddComponent<T>(T component) where T : class, IEntityBehavior => Entity.AddBehavior(component);
    public T? GetComponent<T>() where T : class, IEntityBehavior => Entity.GetBehavior<T>();

    public void SetData<T>(in T value) where T : unmanaged => Entity.Set(value);
    public ref T GetDataRef<T>() where T : unmanaged => ref Entity.GetRef<T>();

    public void Destroy() => Entity.Destroy();

    public virtual void OnSpawn() { }
    public virtual void OnTick(float deltaTime) { }
    public virtual void OnDestroy() { }

    void IEntityBehavior.OnAttach() => OnSpawn();
    void IEntityBehavior.OnTick(float deltaTime) => OnTick(deltaTime);
    void IEntityBehavior.OnDetach() => OnDestroy();
}
