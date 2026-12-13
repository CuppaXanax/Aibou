using Aibou.World;
using Aibou.Networking;

namespace Aibou.World.Networking;

internal sealed class NetComponentStore<T> : INetComponentStore where T : unmanaged
{
    private readonly INetComponentSerializer<T> _serializer;
    private readonly int _maxNetEntities;
    private readonly int _sentSnapshotRingCapacity;

    private readonly T[] _current;
    private readonly bool[] _hasCurrent;
    private readonly T[] _ackedBaselines;
    private readonly bool[] _hasAckedBaseline;
    private readonly T[] _sentSnapshots;
    private readonly bool[] _sentHasValue;
    private readonly FieldOrderKey[] _clientFieldKeys;

    public NetComponentStore(int componentIndex, INetComponentSerializer<T> serializer)
    {
        ComponentIndex = componentIndex;
        _serializer = serializer;
        _maxNetEntities = 0;
        _sentSnapshotRingCapacity = 0;
        _current = [];
        _hasCurrent = [];
        _ackedBaselines = [];
        _hasAckedBaseline = [];
        _sentSnapshots = [];
        _sentHasValue = [];
        _clientFieldKeys = [];
    }

    private NetComponentStore(
        int componentIndex,
        INetComponentSerializer<T> serializer,
        int maxNetEntities,
        int maxConnections,
        int sentSnapshotRingCapacity)
    {
        ComponentIndex = componentIndex;
        _serializer = serializer;
        _maxNetEntities = maxNetEntities;
        _sentSnapshotRingCapacity = sentSnapshotRingCapacity;

        _current = new T[maxNetEntities];
        _hasCurrent = new bool[maxNetEntities];
        _ackedBaselines = new T[maxConnections * maxNetEntities];
        _hasAckedBaseline = new bool[maxConnections * maxNetEntities];
        _sentSnapshots = new T[maxConnections * sentSnapshotRingCapacity];
        _sentHasValue = new bool[maxConnections * sentSnapshotRingCapacity];
        _clientFieldKeys = new FieldOrderKey[maxNetEntities * serializer.FieldCount];
    }

    public int ComponentIndex { get; }
    public string TypeName => _serializer.TypeName;
    public int FieldCount => _serializer.FieldCount;
    public ulong FullFieldMask => FieldCount >= 64 ? ulong.MaxValue : (1UL << FieldCount) - 1UL;

    public INetComponentStore CreateRuntimeInstance(int maxNetEntities, int maxConnections, int sentSnapshotRingCapacity) =>
        new NetComponentStore<T>(ComponentIndex, _serializer, maxNetEntities, maxConnections, sentSnapshotRingCapacity);

    public void ClearEntity(int netIndex, int maxConnections)
    {
        _hasCurrent[netIndex] = false;
        _current[netIndex] = default;
        for (int c = 0; c < maxConnections; c++)
        {
            int idx = c * _maxNetEntities + netIndex;
            _hasAckedBaseline[idx] = false;
            _ackedBaselines[idx] = default;
        }
    }

    public void ClearConnection(int connSlot, int maxNetEntities)
    {
        int start = connSlot * _maxNetEntities;
        Array.Clear(_hasAckedBaseline, start, maxNetEntities);
        Array.Clear(_ackedBaselines, start, maxNetEntities);
    }

    public void ClearClientFieldOrder(int netIndex)
    {
        int fieldCount = FieldCount;
        Array.Clear(_clientFieldKeys, netIndex * fieldCount, fieldCount);
    }

    public bool PollEntity(EntityWorld world, EntityId entityId, int netIndex, out ulong changedMask)
    {
        ComponentTable<T> table = world.Table<T>();
        if (!table.Has(entityId))
        {
            bool had = _hasCurrent[netIndex];
            _hasCurrent[netIndex] = false;
            _current[netIndex] = default;
            changedMask = had ? FullFieldMask : 0UL;
            return had;
        }

        ref T raw = ref table.GetRef(entityId);
        _serializer.Quantize(in raw, out T quantized);

        if (!_hasCurrent[netIndex])
        {
            _hasCurrent[netIndex] = true;
            _current[netIndex] = quantized;
            changedMask = FullFieldMask;
            return true;
        }

        ulong diff = _serializer.ComputeChangeMask(in quantized, in _current[netIndex]);
        if (diff != 0UL)
        {
            _current[netIndex] = quantized;
            changedMask = diff;
            return true;
        }

        changedMask = 0UL;
        return false;
    }

    public bool HasCurrent(int netIndex) => _hasCurrent[netIndex];

    public ulong ComputeMaskAgainstAckedBaseline(int connSlot, int netIndex)
    {
        if (!_hasCurrent[netIndex])
        {
            return 0UL;
        }

        int baseIdx = connSlot * _maxNetEntities + netIndex;
        if (!_hasAckedBaseline[baseIdx])
        {
            return FullFieldMask;
        }

        return _serializer.ComputeChangeMask(in _current[netIndex], in _ackedBaselines[baseIdx]);
    }

    public ulong WriteComponent(
        ref NetBitWriter writer,
        int connSlot,
        int netIndex,
        bool isCreate,
        ulong changeMask,
        int sentSnapshotSlot)
    {
        int snapIdx = connSlot * _sentSnapshotRingCapacity + sentSnapshotSlot;
        bool hasCur = _hasCurrent[netIndex];
        writer.WriteBool(hasCur);
        _sentHasValue[snapIdx] = hasCur;
        if (!hasCur)
        {
            _sentSnapshots[snapIdx] = default;
            return FullFieldMask;
        }

        ref readonly T cur = ref _current[netIndex];
        _sentSnapshots[snapIdx] = cur;

        if (isCreate)
        {
            ulong mask = FullFieldMask;
            writer.WriteBits(mask, FieldCount);
            T zero = default;
            _serializer.WriteDelta(ref writer, in cur, in zero, mask);
            return mask;
        }

        int baseIdx = connSlot * _maxNetEntities + netIndex;
        T baseline = _hasAckedBaseline[baseIdx] ? _ackedBaselines[baseIdx] : default;
        ulong effectiveMask = _hasAckedBaseline[baseIdx] ? (changeMask & FullFieldMask) : FullFieldMask;
        if (effectiveMask == 0UL)
        {
            effectiveMask = FullFieldMask;
        }

        writer.WriteBits(effectiveMask, FieldCount);
        _serializer.WriteDelta(ref writer, in cur, in baseline, effectiveMask);
        return effectiveMask;
    }

    public void PromoteBaselineFromSent(int connSlot, int netIndex, int sentSnapshotSlot, ulong sentFieldMask)
    {
        int snapIdx = connSlot * _sentSnapshotRingCapacity + sentSnapshotSlot;
        int baseIdx = connSlot * _maxNetEntities + netIndex;

        if (!_sentHasValue[snapIdx])
        {
            _hasAckedBaseline[baseIdx] = false;
            _ackedBaselines[baseIdx] = default;
            return;
        }

        ulong masked = sentFieldMask & FullFieldMask;
        if (!_hasAckedBaseline[baseIdx] || masked == FullFieldMask)
        {
            _hasAckedBaseline[baseIdx] = true;
            _ackedBaselines[baseIdx] = _sentSnapshots[snapIdx];
            return;
        }

        if (masked == 0UL)
        {
            return;
        }

        // Merge ONLY the fields in sentFieldMask into the baseline (B1).
        Span<byte> scratch = stackalloc byte[512];
        var w = new NetBitWriter(scratch);
        _serializer.WriteDelta(ref w, in _sentSnapshots[snapIdx], in _ackedBaselines[baseIdx], masked);
        if (!w.Overflowed)
        {
            int len = w.Flush();
            var r = new NetBitReader(scratch.Slice(0, len));
            if (_serializer.TryReadDelta(ref r, in _ackedBaselines[baseIdx], out T merged))
            {
                _ackedBaselines[baseIdx] = merged;
            }
        }
    }

    public bool TryReadAndApply(
        ref NetBitReader reader,
        EntityWorld? world,
        EntityId entityId,
        int netIndex,
        bool isCreate,
        uint packetTick,
        ushort packetSequence)
    {
        if (!reader.TryReadBool(out bool hasValue))
        {
            return false;
        }

        int fieldCount = FieldCount;
        int keyBase = netIndex * fieldCount;

        if (!hasValue)
        {
            if (world is not null && entityId.IsValid)
            {
                bool canRemove = true;
                for (int f = 0; f < fieldCount; f++)
                {
                    ref readonly FieldOrderKey key = ref _clientFieldKeys[keyBase + f];
                    if (key.HasValue && !IsNewerOrEqual(packetTick, packetSequence, key.Tick, key.Sequence))
                    {
                        canRemove = false;
                        break;
                    }
                }

                if (canRemove)
                {
                    for (int f = 0; f < fieldCount; f++)
                    {
                        _clientFieldKeys[keyBase + f] = new FieldOrderKey(packetTick, packetSequence);
                    }
                    world.Table<T>().Remove(entityId);
                }
            }
            return true;
        }

        if (!reader.TryReadBits(fieldCount, out ulong incomingFieldMask))
        {
            return false;
        }

        bool hasExisting = false;
        T existing = default;
        if (world is not null && entityId.IsValid)
        {
            ComponentTable<T> table = world.Table<T>();
            if (table.Has(entityId))
            {
                existing = table.GetRef(entityId);
                hasExisting = true;
            }
        }

        T baseline = (!isCreate && hasExisting) ? existing : default;
        if (!_serializer.TryReadDelta(ref reader, in baseline, out T decoded))
        {
            return false;
        }

        if (world is null || !entityId.IsValid)
        {
            return true;
        }

        ulong applyMask = 0UL;
        for (int f = 0; f < fieldCount; f++)
        {
            ulong bit = 1UL << f;
            if ((incomingFieldMask & bit) == 0UL)
            {
                continue;
            }

            ref FieldOrderKey key = ref _clientFieldKeys[keyBase + f];
            if (!key.HasValue || IsNewer(packetTick, packetSequence, key.Tick, key.Sequence))
            {
                key = new FieldOrderKey(packetTick, packetSequence);
                applyMask |= bit;
            }
        }

        if (applyMask == 0UL)
        {
            return true;
        }

        if (!hasExisting || applyMask == incomingFieldMask)
        {
            world.Table<T>().Set(entityId, in decoded);
            return true;
        }

        // Partial reorder: merge ONLY the newer fields in applyMask onto existing (B2).
        Span<byte> scratch = stackalloc byte[512];
        var w = new NetBitWriter(scratch);
        _serializer.WriteDelta(ref w, in decoded, in existing, applyMask);
        if (!w.Overflowed)
        {
            int len = w.Flush();
            var r = new NetBitReader(scratch.Slice(0, len));
            if (_serializer.TryReadDelta(ref r, in existing, out T merged))
            {
                world.Table<T>().Set(entityId, in merged);
            }
        }

        return true;
    }

    private static bool IsNewer(uint tickA, ushort seqA, uint tickB, ushort seqB)
    {
        int tickDiff = unchecked((int)(tickA - tickB));
        if (tickDiff != 0)
        {
            return tickDiff > 0;
        }

        return unchecked((short)(seqA - seqB)) > 0;
    }

    private static bool IsNewerOrEqual(uint tickA, ushort seqA, uint tickB, ushort seqB)
    {
        int tickDiff = unchecked((int)(tickA - tickB));
        if (tickDiff != 0)
        {
            return tickDiff > 0;
        }

        return unchecked((short)(seqA - seqB)) >= 0;
    }

    private struct FieldOrderKey(uint tick, ushort sequence)
    {
        public uint Tick = tick;
        public ushort Sequence = sequence;
        public bool HasValue = true;
    }
}
