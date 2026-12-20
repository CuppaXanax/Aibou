using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

internal sealed class NetComponentStore<T> : INetComponentStore where T : unmanaged
{
    private readonly INetComponentSerializer<T> _serializer;
    private readonly int _maxNetEntities;
    private readonly int _baselineRingDepth;
    private readonly int _sentSnapshotRingCapacity;

    // Shared K-baseline ring per object: O(maxNetEntities * K) instead of O(maxConnections * maxNetEntities).
    private readonly T[] _baselineValues;
    private readonly uint[] _baselineVersions;
    private readonly byte[] _currentSlot;
    private readonly uint[] _currentVersion;
    private readonly uint[] _nextVersion;

    // Raw-value cache for fast byte-equality skip before quantizing.
    private readonly T[] _lastRawValues;
    private readonly bool[] _hasLastRaw;
    private ComponentTable<T>? _cachedTable;

    // Per-connection sparse acked-baseline set (capped to maxInScopePerConnection, default 1024).
    private readonly SparseBaselineSet[] _connBaselines;
    private readonly SentBaselineRef[][] _connSentRefs;
    private readonly long[] _evictionFallbacks;

    // Client-side per-field ordering table.
    private readonly FieldOrderKey[] _clientFieldKeys;
    private readonly byte[] _mergeScratch;

    public NetComponentStore(int componentIndex, INetComponentSerializer<T> serializer)
    {
        ComponentIndex = componentIndex;
        _serializer = serializer;
        _maxNetEntities = 0;
        _baselineRingDepth = 4;
        _sentSnapshotRingCapacity = 0;
        _baselineValues = [];
        _baselineVersions = [];
        _currentSlot = [];
        _currentVersion = [];
        _nextVersion = [];
        _lastRawValues = [];
        _hasLastRaw = [];
        _connBaselines = [];
        _connSentRefs = [];
        _evictionFallbacks = [];
        _clientFieldKeys = [];
        _mergeScratch = [];
    }

    private NetComponentStore(
        int componentIndex,
        INetComponentSerializer<T> serializer,
        int maxNetEntities,
        int maxConnections,
        int sentSnapshotRingCapacity,
        int baselineRingDepth,
        int maxInScopePerConnection)
    {
        ComponentIndex = componentIndex;
        _serializer = serializer;
        _maxNetEntities = maxNetEntities;
        _baselineRingDepth = System.Math.Max(1, baselineRingDepth);
        _sentSnapshotRingCapacity = sentSnapshotRingCapacity;

        int ringTotal = maxNetEntities * _baselineRingDepth;
        _baselineValues = new T[ringTotal];
        _baselineVersions = new uint[ringTotal];
        _currentSlot = new byte[maxNetEntities];
        _currentVersion = new uint[maxNetEntities];
        _nextVersion = new uint[maxNetEntities];
        _lastRawValues = new T[maxNetEntities];
        _hasLastRaw = new bool[maxNetEntities];

        int sparseCap = System.Math.Max(1, maxInScopePerConnection);
        _connBaselines = new SparseBaselineSet[maxConnections];
        _connSentRefs = new SentBaselineRef[maxConnections][];
        _evictionFallbacks = new long[maxConnections];
        for (int c = 0; c < maxConnections; c++)
        {
            _connBaselines[c] = new SparseBaselineSet(sparseCap);
            _connSentRefs[c] = new SentBaselineRef[sentSnapshotRingCapacity];
        }

        _clientFieldKeys = new FieldOrderKey[maxNetEntities * serializer.FieldCount];
        _mergeScratch = new byte[PacketBufferPool.SafePayloadBudget];
    }

    public int ComponentIndex { get; }
    public string TypeName => _serializer.TypeName;
    public int FieldCount => _serializer.FieldCount;
    public ulong FullFieldMask => FieldCount >= 64 ? ulong.MaxValue : (1UL << FieldCount) - 1UL;

    public long BaselineEvictionFallbackCount
    {
        get
        {
            long sum = 0;
            for (int i = 0; i < _evictionFallbacks.Length; i++)
            {
                sum += _evictionFallbacks[i];
            }
            return sum;
        }
    }

    public long EstimatedMemoryBytes
    {
        get
        {
            long tSize = Unsafe.SizeOf<T>();
            long total =
                (_baselineValues.LongLength * tSize) +
                (_baselineVersions.LongLength * sizeof(uint)) +
                _currentSlot.LongLength +
                (_currentVersion.LongLength * sizeof(uint)) +
                (_nextVersion.LongLength * sizeof(uint)) +
                (_lastRawValues.LongLength * tSize) +
                _hasLastRaw.LongLength +
                (_evictionFallbacks.LongLength * sizeof(long)) +
                (_clientFieldKeys.LongLength * Unsafe.SizeOf<FieldOrderKey>()) +
                _mergeScratch.LongLength;

            for (int c = 0; c < _connBaselines.Length; c++)
            {
                total += _connBaselines[c].EstimatedMemoryBytes;
                total += _connSentRefs[c].LongLength * Unsafe.SizeOf<SentBaselineRef>();
            }

            return total;
        }
    }

    public INetComponentStore CreateRuntimeInstance(
        int maxNetEntities,
        int maxConnections,
        int sentSnapshotRingCapacity,
        int baselineRingDepth,
        int maxInScopePerConnection) =>
        new NetComponentStore<T>(
            ComponentIndex,
            _serializer,
            maxNetEntities,
            maxConnections,
            sentSnapshotRingCapacity,
            baselineRingDepth,
            maxInScopePerConnection);

    public void ClearEntity(int netIndex, int maxConnections)
    {
        int ringBase = netIndex * _baselineRingDepth;
        Array.Clear(_baselineValues, ringBase, _baselineRingDepth);
        Array.Clear(_baselineVersions, ringBase, _baselineRingDepth);
        _currentSlot[netIndex] = 0;
        _currentVersion[netIndex] = 0;
        _nextVersion[netIndex] = 0;
        _lastRawValues[netIndex] = default;
        _hasLastRaw[netIndex] = false;

        for (int c = 0; c < maxConnections && c < _connBaselines.Length; c++)
        {
            _connBaselines[c].Remove(netIndex);
        }
    }

    public void ClearConnection(int connSlot)
    {
        if ((uint)connSlot < (uint)_connBaselines.Length)
        {
            _connBaselines[connSlot].Clear();
            Array.Clear(_connSentRefs[connSlot], 0, _connSentRefs[connSlot].Length);
        }
    }

    public void ClearClientFieldOrder(int netIndex)
    {
        int fieldCount = FieldCount;
        Array.Clear(_clientFieldKeys, netIndex * fieldCount, fieldCount);
    }

    public void PreparePoll(EntityWorld world)
    {
        _cachedTable = world.Table<T>();
    }

    public void EndPoll()
    {
        _cachedTable = null;
    }

    public bool PollEntity(EntityWorld world, EntityId entityId, int netIndex, out ulong changedMask)
    {
        return PollEntityFromTable(world.Table<T>(), entityId, netIndex, out changedMask);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool PollEntityPrepared(EntityId entityId, int netIndex, out ulong changedMask)
    {
        return PollEntityFromTable(_cachedTable!, entityId, netIndex, out changedMask);
    }

    public void PollRange(
        int[] activeNetIndices,
        EntityId[] slotEntities,
        bool[] slotPendingDestroy,
        int[] pollFrequency,
        uint[] lastPolledTick,
        bool[] hasPolledOnce,
        bool hasCustomPollFrequency,
        uint tickVal,
        int start,
        int end)
    {
        ComponentTable<T> table = _cachedTable!;
        if (!hasCustomPollFrequency)
        {
            for (int i = start; i < end; i++)
            {
                int netIndex = activeNetIndices[i];
                if (slotPendingDestroy[netIndex])
                {
                    continue;
                }

                EntityId entityId = slotEntities[netIndex];
                if (!entityId.IsValid)
                {
                    continue;
                }

                PollEntityFromTable(table, entityId, netIndex, out _);
            }

            return;
        }

        for (int i = start; i < end; i++)
        {
            int netIndex = activeNetIndices[i];
            if (slotPendingDestroy[netIndex])
            {
                continue;
            }

            int freq = pollFrequency[netIndex];
            if (!ReplicationFrequencyPolicy.IsPollDue(
                    freq,
                    hasPolledOnce[netIndex],
                    lastPolledTick[netIndex],
                    tickVal))
            {
                continue;
            }

            EntityId entityId = slotEntities[netIndex];
            if (!entityId.IsValid)
            {
                continue;
            }

            PollEntityFromTable(table, entityId, netIndex, out _);
        }
    }

    private bool PollEntityFromTable(ComponentTable<T> table, EntityId entityId, int netIndex, out ulong changedMask)
    {
        if (!table.Has(entityId))
        {
            _hasLastRaw[netIndex] = false;
            bool had = _currentVersion[netIndex] != 0u;
            if (had)
            {
                _currentVersion[netIndex] = 0u;
                int ringBase = netIndex * _baselineRingDepth;
                Array.Clear(_baselineVersions, ringBase, _baselineRingDepth);
                changedMask = FullFieldMask;
                return true;
            }

            changedMask = 0UL;
            return false;
        }

        ref T raw = ref table.GetRef(entityId);
        if (_hasLastRaw[netIndex] && RawEquals(in raw, in _lastRawValues[netIndex]))
        {
            changedMask = 0UL;
            return false;
        }

        _lastRawValues[netIndex] = raw;
        _hasLastRaw[netIndex] = true;
        _serializer.Quantize(in raw, out T quantized);

        uint curVer = _currentVersion[netIndex];
        if (curVer == 0u)
        {
            uint ver = NextVersion(netIndex);
            int ringIdx = netIndex * _baselineRingDepth;
            _baselineValues[ringIdx] = quantized;
            _baselineVersions[ringIdx] = ver;
            _currentSlot[netIndex] = 0;
            _currentVersion[netIndex] = ver;
            changedMask = FullFieldMask;
            return true;
        }

        int curRingIdx = (netIndex * _baselineRingDepth) + _currentSlot[netIndex];
        ulong diff = _serializer.ComputeChangeMask(in quantized, in _baselineValues[curRingIdx]);
        if (diff != 0UL)
        {
            byte nextSlot = (byte)((_currentSlot[netIndex] + 1) % _baselineRingDepth);
            uint ver = NextVersion(netIndex);
            int nextRingIdx = (netIndex * _baselineRingDepth) + nextSlot;
            _baselineValues[nextRingIdx] = quantized;
            _baselineVersions[nextRingIdx] = ver;
            _currentSlot[netIndex] = nextSlot;
            _currentVersion[netIndex] = ver;
            changedMask = diff;
            return true;
        }

        changedMask = 0UL;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool RawEquals(in T a, in T b)
    {
        int size = Unsafe.SizeOf<T>();
        ref byte ra = ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in a));
        ref byte rb = ref Unsafe.As<T, byte>(ref Unsafe.AsRef(in b));
        if (size == 4)
        {
            return Unsafe.ReadUnaligned<uint>(ref ra) == Unsafe.ReadUnaligned<uint>(ref rb);
        }

        if (size == 8)
        {
            return Unsafe.ReadUnaligned<ulong>(ref ra) == Unsafe.ReadUnaligned<ulong>(ref rb);
        }

        if (size == 16)
        {
            return Unsafe.ReadUnaligned<ulong>(ref ra) == Unsafe.ReadUnaligned<ulong>(ref rb)
                && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref ra, 8)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref rb, 8));
        }

        if (size == 28)
        {
            return Unsafe.ReadUnaligned<ulong>(ref ra) == Unsafe.ReadUnaligned<ulong>(ref rb)
                && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref ra, 8)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref rb, 8))
                && Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref ra, 16)) == Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref rb, 16))
                && Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref ra, 24)) == Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref rb, 24));
        }

        ReadOnlySpan<byte> sa = MemoryMarshal.CreateReadOnlySpan(ref ra, size);
        ReadOnlySpan<byte> sb = MemoryMarshal.CreateReadOnlySpan(ref rb, size);
        return sa.SequenceEqual(sb);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasCurrent(int netIndex) => _currentVersion[netIndex] != 0u;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint GetCurrentVersion(int netIndex) => _currentVersion[netIndex];

    public ulong ComputeMaskAgainstAckedBaseline(int connSlot, int netIndex)
    {
        uint curVer = _currentVersion[netIndex];
        if (curVer == 0u)
        {
            return 0UL;
        }

        int curRingIdx = (netIndex * _baselineRingDepth) + _currentSlot[netIndex];
        if (TryGetValidAckedBaseline(connSlot, netIndex, out int ackRingIdx, out _))
        {
            return _serializer.ComputeChangeMask(in _baselineValues[curRingIdx], in _baselineValues[ackRingIdx]);
        }

        return FullFieldMask;
    }

    public ulong WriteComponent(
        ref NetBitWriter writer,
        int connSlot,
        int netIndex,
        bool isCreate,
        ulong changeMask,
        int sentSnapshotSlot)
    {
        uint curVer = _currentVersion[netIndex];
        bool hasCur = curVer != 0u;
        writer.WriteBool(hasCur);

        if (!hasCur)
        {
            _connSentRefs[connSlot][sentSnapshotSlot] = new SentBaselineRef(0, 0u, false);
            return FullFieldMask;
        }

        byte curSlot = _currentSlot[netIndex];
        int curRingIdx = (netIndex * _baselineRingDepth) + curSlot;
        ref readonly T cur = ref _baselineValues[curRingIdx];
        _connSentRefs[connSlot][sentSnapshotSlot] = new SentBaselineRef(curSlot, curVer, true);

        if (isCreate)
        {
            ulong mask = FullFieldMask;
            writer.WriteBits(mask, FieldCount);
            T zero = default;
            _serializer.WriteDelta(ref writer, in cur, in zero, mask);
            return mask;
        }

        if (TryGetValidAckedBaseline(connSlot, netIndex, out int ackRingIdx, out bool wasEvicted))
        {
            ulong effectiveMask = changeMask & FullFieldMask;
            if (effectiveMask == 0UL)
            {
                effectiveMask = _serializer.ComputeChangeMask(in cur, in _baselineValues[ackRingIdx]);
                if (effectiveMask == 0UL)
                {
                    effectiveMask = FullFieldMask;
                }
            }

            writer.WriteBits(effectiveMask, FieldCount);
            _serializer.WriteDelta(ref writer, in cur, in _baselineValues[ackRingIdx], effectiveMask);
            return effectiveMask;
        }

        // Baseline missing or evicted from shared K-ring: fall back to default-state baseline.
        if (wasEvicted)
        {
            _evictionFallbacks[connSlot]++;
        }

        ulong fallbackMask = FullFieldMask;
        writer.WriteBits(fallbackMask, FieldCount);
        T defaultBaseline = default;
        _serializer.WriteDelta(ref writer, in cur, in defaultBaseline, fallbackMask);
        return fallbackMask;
    }

    public void PromoteBaselineFromSent(int connSlot, int netIndex, int sentSnapshotSlot, ulong sentFieldMask)
    {
        _ = sentFieldMask;
        SentBaselineRef sentRef = _connSentRefs[connSlot][sentSnapshotSlot];
        if (!sentRef.HasValue)
        {
            _connBaselines[connSlot].Remove(netIndex);
            return;
        }

        int ringIdx = (netIndex * _baselineRingDepth) + sentRef.Slot;
        if (_baselineVersions[ringIdx] == sentRef.Version)
        {
            // Only advance if this acked version is newer than any already-acked version.
            if (!_connBaselines[connSlot].TryGet(netIndex, out _, out uint existingVer) ||
                IsVersionNewer(sentRef.Version, existingVer))
            {
                _connBaselines[connSlot].Set(netIndex, sentRef.Slot, sentRef.Version);
            }
        }
        else
        {
            // Shared K-ring already evicted sentRef.Slot before ack arrived; next write falls back to default baseline.
            _connBaselines[connSlot].Remove(netIndex);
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
                    world.Table<T>().Remove(entityId);
                    for (int f = 0; f < fieldCount; f++)
                    {
                        _clientFieldKeys[keyBase + f] = new FieldOrderKey(packetTick, packetSequence);
                    }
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
        if (!_serializer.TryReadDelta(ref reader, in baseline, out T decoded) || reader.HasError)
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

            ref readonly FieldOrderKey key = ref _clientFieldKeys[keyBase + f];
            if (!key.HasValue || IsNewer(packetTick, packetSequence, key.Tick, key.Sequence))
            {
                applyMask |= bit;
            }
        }

        if (applyMask == 0UL)
        {
            return true;
        }

        if (hasExisting && applyMask != incomingFieldMask)
        {
            // Re-encode only newer fields. A failed merge must leave the packet retryable.
            var writer = new NetBitWriter(_mergeScratch);
            _serializer.WriteDelta(ref writer, in decoded, in existing, applyMask);
            int length = writer.Flush();
            if (writer.Overflowed)
            {
                return false;
            }

            var mergeReader = new NetBitReader(_mergeScratch.AsSpan(0, length));
            if (!_serializer.TryReadDelta(ref mergeReader, in existing, out decoded) || mergeReader.HasError)
            {
                return false;
            }
        }

        world.Table<T>().Set(entityId, in decoded);
        while (applyMask != 0)
        {
            int field = BitOperations.TrailingZeroCount(applyMask);
            _clientFieldKeys[keyBase + field] = new FieldOrderKey(packetTick, packetSequence);
            applyMask &= applyMask - 1;
        }

        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryGetValidAckedBaseline(int connSlot, int netIndex, out int ringIdx, out bool wasEvicted)
    {
        if (_connBaselines[connSlot].TryGet(netIndex, out byte slot, out uint version) && version != 0u)
        {
            int idx = (netIndex * _baselineRingDepth) + slot;
            if (_baselineVersions[idx] == version)
            {
                ringIdx = idx;
                wasEvicted = false;
                return true;
            }

            // Entry was present in connection's sparse set, but the shared K-ring overwrote that slot.
            ringIdx = -1;
            wasEvicted = true;
            return false;
        }

        ringIdx = -1;
        wasEvicted = false;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint NextVersion(int netIndex)
    {
        uint v = unchecked(_nextVersion[netIndex] + 1u);
        if (v == 0u)
        {
            v = 1u;
        }

        _nextVersion[netIndex] = v;
        return v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsVersionNewer(uint a, uint b) => unchecked((int)(a - b)) > 0;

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

    private readonly struct SentBaselineRef(byte slot, uint version, bool hasValue)
    {
        public readonly byte Slot = slot;
        public readonly uint Version = version;
        public readonly bool HasValue = hasValue;
    }

    private struct FieldOrderKey(uint tick, ushort sequence)
    {
        public uint Tick = tick;
        public ushort Sequence = sequence;
        public bool HasValue = true;
    }

    private sealed class SparseBaselineSet
    {
        private readonly int _capacity;
        private readonly int _hashMask;
        private readonly int[] _keys;
        private readonly byte[] _slots;
        private readonly uint[] _versions;
        private int _count;
        private int _evictionCursor;

        public SparseBaselineSet(int capacity)
        {
            _capacity = capacity;
            int hashSize = 1;
            while (hashSize < capacity * 2)
            {
                hashSize <<= 1;
            }

            _hashMask = hashSize - 1;
            _keys = new int[hashSize];
            _slots = new byte[hashSize];
            _versions = new uint[hashSize];
            Array.Fill(_keys, -1);
        }

        public long EstimatedMemoryBytes =>
            (_keys.LongLength * sizeof(int)) +
            _slots.LongLength +
            (_versions.LongLength * sizeof(uint));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGet(int key, out byte slot, out uint version)
        {
            int idx = Hash(key) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int k = _keys[idx];
                if (k == key)
                {
                    slot = _slots[idx];
                    version = _versions[idx];
                    return true;
                }

                if (k == -1)
                {
                    slot = 0;
                    version = 0u;
                    return false;
                }

                idx = (idx + 1) & _hashMask;
            }

            slot = 0;
            version = 0u;
            return false;
        }

        public void Set(int key, byte baselineSlot, uint version)
        {
            int idx = Hash(key) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int k = _keys[idx];
                if (k == key)
                {
                    _slots[idx] = baselineSlot;
                    _versions[idx] = version;
                    return;
                }

                if (k == -1)
                {
                    if (_count >= _capacity)
                    {
                        // Evict an occupied slot round-robin to stay strictly capped at _capacity.
                        EvictOne();
                        Set(key, baselineSlot, version);
                        return;
                    }

                    _keys[idx] = key;
                    _slots[idx] = baselineSlot;
                    _versions[idx] = version;
                    _count++;
                    return;
                }

                idx = (idx + 1) & _hashMask;
            }
        }

        public void Remove(int key)
        {
            int idx = Hash(key) & _hashMask;
            while (_keys[idx] != key)
            {
                if (_keys[idx] == -1)
                {
                    return;
                }

                idx = (idx + 1) & _hashMask;
            }

            int next = (idx + 1) & _hashMask;
            while (_keys[next] != -1)
            {
                int ideal = Hash(_keys[next]) & _hashMask;
                bool shouldMove = next > idx
                    ? (ideal <= idx || ideal > next)
                    : (ideal <= idx && ideal > next);
                if (shouldMove)
                {
                    _keys[idx] = _keys[next];
                    _slots[idx] = _slots[next];
                    _versions[idx] = _versions[next];
                    idx = next;
                }

                next = (next + 1) & _hashMask;
            }

            _keys[idx] = -1;
            _slots[idx] = 0;
            _versions[idx] = 0u;
            _count--;
        }

        public void Clear()
        {
            if (_count == 0)
            {
                return;
            }

            Array.Fill(_keys, -1);
            Array.Clear(_slots, 0, _slots.Length);
            Array.Clear(_versions, 0, _versions.Length);
            _count = 0;
            _evictionCursor = 0;
        }

        private void EvictOne()
        {
            int len = _keys.Length;
            for (int i = 0; i < len; i++)
            {
                int slot = (_evictionCursor + i) & _hashMask;
                if (_keys[slot] != -1)
                {
                    _evictionCursor = (slot + 1) & _hashMask;
                    Remove(_keys[slot]);
                    return;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash(int key) => unchecked((int)((uint)key * 2654435761u));
    }
}
