namespace Aibou.World;

internal interface IComponentTable
{
    long StructuralVersion { get; }
    Type ComponentType { get; }
    int ComponentSize { get; }
    bool Has(EntityId id);
    /// <summary>Copies the entity's component into a new object. For diagnostics only: it allocates.</summary>
    object GetBoxed(EntityId id);
    void OnEntityDestroyed(int slotIndex);
    void Clear();
}
