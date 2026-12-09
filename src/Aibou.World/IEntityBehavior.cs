namespace Aibou.World;

/// <summary>
/// Idiomatic C# stateful behavior attached to an EntityId (Gear 2).
/// </summary>
public interface IEntityBehavior
{
    Entity Entity { get; set; }
    void OnAttach() { }
    void OnTick(float deltaTime) { }
    void OnSyncToEngine() { }
    void OnDetach() { }
}
