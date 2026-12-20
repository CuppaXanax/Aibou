namespace Aibou.World;

internal interface IComponentTable
{
    long StructuralVersion { get; }
    bool Has(EntityId id);
    void OnEntityDestroyed(int slotIndex);
    void Clear();
}
