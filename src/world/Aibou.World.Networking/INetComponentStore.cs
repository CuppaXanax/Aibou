using Aibou.World;
using Aibou.Networking;

namespace Aibou.World.Networking;

internal interface INetComponentStore
{
    int ComponentIndex { get; }
    string TypeName { get; }
    int FieldCount { get; }
    ulong FullFieldMask { get; }
    long BaselineEvictionFallbackCount { get; }
    long EstimatedMemoryBytes { get; }

    INetComponentStore CreateRuntimeInstance(
        int maxNetEntities,
        int maxConnections,
        int sentSnapshotRingCapacity,
        int baselineRingDepth,
        int maxInScopePerConnection);

    void ClearEntity(int netIndex, int maxConnections);
    void ClearConnection(int connSlot);
    void ClearClientFieldOrder(int netIndex);

    void PreparePoll(EntityWorld world);
    void EndPoll();
    bool PollEntity(EntityWorld world, EntityId entityId, int netIndex, out ulong changedMask);
    bool PollEntityPrepared(EntityId entityId, int netIndex, out ulong changedMask);
    void PollRange(
        int[] activeNetIndices,
        EntityId[] slotEntities,
        bool[] slotPendingDestroy,
        int[] pollFrequency,
        uint[] lastPolledTick,
        bool[] hasPolledOnce,
        bool hasCustomPollFrequency,
        uint tickVal,
        int start,
        int end);
    bool HasCurrent(int netIndex);
    uint GetCurrentVersion(int netIndex);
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
