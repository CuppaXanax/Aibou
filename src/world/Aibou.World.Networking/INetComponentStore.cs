using Aibou.World;
using Aibou.Networking;

namespace Aibou.World.Networking;

internal interface INetComponentStore
{
    int ComponentIndex { get; }
    string TypeName { get; }
    int FieldCount { get; }
    ulong FullFieldMask { get; }

    INetComponentStore CreateRuntimeInstance(int maxNetEntities, int maxConnections, int sentSnapshotRingCapacity);

    void ClearEntity(int netIndex, int maxConnections);
    void ClearConnection(int connSlot, int maxNetEntities);
    void ClearClientFieldOrder(int netIndex);

    bool PollEntity(EntityWorld world, EntityId entityId, int netIndex, out ulong changedMask);
    bool HasCurrent(int netIndex);
    ulong ComputeMaskAgainstAckedBaseline(int connSlot, int netIndex);

    ulong WriteComponent(
        ref NetBitWriter writer,
        int connSlot,
        int netIndex,
        bool isCreate,
        ulong changeMask,
        int sentSnapshotSlot);

    void PromoteBaselineFromSent(int connSlot, int netIndex, int sentSnapshotSlot, ulong sentFieldMask);

    bool TryReadAndApply(
        ref NetBitReader reader,
        EntityWorld? world,
        EntityId entityId,
        int netIndex,
        bool isCreate,
        uint packetTick,
        ushort packetSequence);
}
