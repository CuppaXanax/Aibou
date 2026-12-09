using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Ergonomic C# gameplay actor facade backed by contiguous TransformStorage slots.
/// </summary>
public class Actor
{
    private readonly List<ActorComponent> _components = [];

    public ActorId Id { get; internal set; }
    public string Name { get; set; } = string.Empty;
    public World World { get; internal set; } = null!;
    public bool IsDestroyed { get; internal set; }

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

    public void SetParent(Actor? parent) => World.Transforms.SetParent(Id, parent is not null ? parent.Id : ActorId.Invalid);

    public T AddComponent<T>() where T : ActorComponent, new()
    {
        var comp = new T { Owner = this, World = World };
        _components.Add(comp);
        comp.OnAttach();
        return comp;
    }

    public T AddComponent<T>(T component) where T : ActorComponent
    {
        component.Owner = this;
        component.World = World;
        _components.Add(component);
        component.OnAttach();
        return component;
    }

    public T? GetComponent<T>() where T : ActorComponent
    {
        for (int i = 0; i < _components.Count; i++)
        {
            if (_components[i] is T match) return match;
        }
        return null;
    }

    public void Destroy() => World.Destroy(this);

    public virtual void OnSpawn() { }
    public virtual void OnTick(float deltaTime) { }
    public virtual void OnDestroy() { }

    internal void TickComponents(float deltaTime)
    {
        for (int i = 0; i < _components.Count; i++)
        {
            _components[i].OnTick(deltaTime);
        }
    }

    internal void SyncComponentsToEngine()
    {
        for (int i = 0; i < _components.Count; i++)
        {
            _components[i].OnSyncToEngine();
        }
    }

    internal void DetachAllComponents()
    {
        for (int i = _components.Count - 1; i >= 0; i--)
        {
            _components[i].OnDetach();
        }
        _components.Clear();
    }
}
