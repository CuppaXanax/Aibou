namespace Aibou.World;

internal interface IComponentTable
{
    bool Has(EntityId id);
    void OnEntityDestroyed(int slotIndex);
    void Clear();
}
