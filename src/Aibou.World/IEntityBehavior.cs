namespace Aibou.World;

/// <summary>
/// Defines a managed behavior attached to an entity to receive lifecycle and per-frame update callbacks.
/// </summary>
public interface IEntityBehavior
{
    Entity Entity { get; set; }
    void OnAttach() { }
    void OnTick(float deltaTime) { }
    void OnSyncToEngine() { }
    void OnDetach() { }
}
