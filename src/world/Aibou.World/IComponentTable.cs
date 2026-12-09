namespace Aibou.World;

internal interface IComponentTable
{
    void OnEntityDestroyed(int slotIndex);
    void Clear();
}
