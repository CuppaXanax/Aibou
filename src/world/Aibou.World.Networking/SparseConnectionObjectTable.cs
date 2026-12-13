using System.Runtime.CompilerServices;

namespace Aibou.World.Networking;

/// <summary>
/// Per-connection sparse open-addressed table mapping in-scope <c>netIndex</c> values to replication state, in-flight counters, dirty masks, and last-seen store versions with zero steady-state allocations.
/// </summary>
internal sealed class SparseConnectionObjectTable
{
    private readonly int _capacity;
    private readonly int _componentCount;
    private readonly int _hashMask;
    private readonly int[] _hashKeys;
    private readonly int[] _hashDense;
    private int _evictionCursor;

    public readonly int[] NetIndices;
    public readonly byte[] ObjectState;
    public readonly int[] ObjectInFlightCount;
    public readonly uint[] LastRelevantFrame;
    public readonly uint[] StateEnteredTick;
    public readonly uint[] DirtySinceTick;
    public readonly ulong[] PendingDirtyMask;
    public readonly uint[] LastSeenVersion;
    public int Count;

    public SparseConnectionObjectTable(int capacity, int componentCount)
    {
        _capacity = capacity;
        _componentCount = System.Math.Max(1, componentCount);

        int hashSize = 1;
        while (hashSize < capacity * 2)
        {
            hashSize <<= 1;
        }

        _hashMask = hashSize - 1;
        _hashKeys = new int[hashSize];
        _hashDense = new int[hashSize];
        Array.Fill(_hashKeys, -1);
        Array.Fill(_hashDense, -1);

        NetIndices = new int[capacity];
        ObjectState = new byte[capacity];
        ObjectInFlightCount = new int[capacity];
        LastRelevantFrame = new uint[capacity];
        StateEnteredTick = new uint[capacity];
        DirtySinceTick = new uint[capacity];
        PendingDirtyMask = new ulong[capacity * _componentCount];
        LastSeenVersion = new uint[capacity * _componentCount];
    }

    public int Capacity => _capacity;

    public long EstimatedMemoryBytes =>
        (_hashKeys.LongLength * sizeof(int)) +
        (_hashDense.LongLength * sizeof(int)) +
        (NetIndices.LongLength * sizeof(int)) +
        ObjectState.LongLength +
        (ObjectInFlightCount.LongLength * sizeof(int)) +
        (LastRelevantFrame.LongLength * sizeof(uint)) +
        (StateEnteredTick.LongLength * sizeof(uint)) +
        (DirtySinceTick.LongLength * sizeof(uint)) +
        (PendingDirtyMask.LongLength * sizeof(ulong)) +
        (LastSeenVersion.LongLength * sizeof(uint));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int FindDenseIndex(int netIndex)
    {
        int slot = Hash(netIndex) & _hashMask;
        for (int probe = 0; probe <= _hashMask; probe++)
        {
            int key = _hashKeys[slot];
            if (key == netIndex)
            {
                return _hashDense[slot];
            }

            if (key == -1)
            {
                return -1;
            }

            slot = (slot + 1) & _hashMask;
        }

        return -1;
    }

    public bool TryGetOrAdd(int netIndex, uint currentRelevantFrame, byte evictableCreateState, out int denseIdx, out bool added)
    {
        int existing = FindDenseIndex(netIndex);
        if (existing >= 0)
        {
            denseIdx = existing;
            added = false;
            return true;
        }

        if (Count >= _capacity)
        {
            int evictIdx = FindSafeEvictionIndex(currentRelevantFrame, evictableCreateState);
            if (evictIdx < 0)
            {
                denseIdx = -1;
                added = false;
                return false;
            }

            _evictionCursor = (evictIdx + 1) % _capacity;
            RemoveAtDense(evictIdx);
        }

        denseIdx = Count++;
        NetIndices[denseIdx] = netIndex;
        ObjectState[denseIdx] = 0;
        ObjectInFlightCount[denseIdx] = 0;
        LastRelevantFrame[denseIdx] = currentRelevantFrame;
        StateEnteredTick[denseIdx] = 0;
        DirtySinceTick[denseIdx] = 0;
        Array.Clear(PendingDirtyMask, denseIdx * _componentCount, _componentCount);
        Array.Clear(LastSeenVersion, denseIdx * _componentCount, _componentCount);
        InsertHash(netIndex, denseIdx);
        added = true;
        return true;
    }

    private int FindSafeEvictionIndex(uint currentRelevantFrame, byte evictableCreateState)
    {
        // Only evict ObjWaitOnCreateAck entries with zero packets in flight (never delivered to client).
        // Never silently evict ObjCreated or ObjWaitOnDestroyAck entries, which would leave ghosts on the client.
        int fallbackIdx = -1;
        for (int offset = 0; offset < Count; offset++)
        {
            int idx = (_evictionCursor + offset) % Count;
            if (ObjectInFlightCount[idx] > 0 || ObjectState[idx] != evictableCreateState)
            {
                continue;
            }

            if (LastRelevantFrame[idx] != currentRelevantFrame)
            {
                return idx;
            }

            if (fallbackIdx < 0)
            {
                fallbackIdx = idx;
            }
        }

        return fallbackIdx;
    }

    public bool Remove(int netIndex)
    {
        int denseIdx = FindDenseIndex(netIndex);
        if (denseIdx < 0)
        {
            return false;
        }

        RemoveAtDense(denseIdx);
        return true;
    }

    public void RemoveAtDense(int denseIdx)
    {
        int removedKey = NetIndices[denseIdx];
        RemoveHash(removedKey);

        int lastIdx = --Count;
        if (denseIdx != lastIdx)
        {
            int movedKey = NetIndices[lastIdx];
            NetIndices[denseIdx] = movedKey;
            ObjectState[denseIdx] = ObjectState[lastIdx];
            ObjectInFlightCount[denseIdx] = ObjectInFlightCount[lastIdx];
            LastRelevantFrame[denseIdx] = LastRelevantFrame[lastIdx];
            StateEnteredTick[denseIdx] = StateEnteredTick[lastIdx];
            DirtySinceTick[denseIdx] = DirtySinceTick[lastIdx];
            Array.Copy(PendingDirtyMask, lastIdx * _componentCount, PendingDirtyMask, denseIdx * _componentCount, _componentCount);
            Array.Copy(LastSeenVersion, lastIdx * _componentCount, LastSeenVersion, denseIdx * _componentCount, _componentCount);
            UpdateHash(movedKey, denseIdx);
        }

        ObjectState[lastIdx] = 0;
        ObjectInFlightCount[lastIdx] = 0;
        LastRelevantFrame[lastIdx] = 0;
        StateEnteredTick[lastIdx] = 0;
        DirtySinceTick[lastIdx] = 0;
        Array.Clear(PendingDirtyMask, lastIdx * _componentCount, _componentCount);
        Array.Clear(LastSeenVersion, lastIdx * _componentCount, _componentCount);
    }

    public void SetAllComponentsDirty(int denseIdx, INetComponentStore[] stores)
    {
        int baseIdx = denseIdx * _componentCount;
        for (int s = 0; s < stores.Length; s++)
        {
            PendingDirtyMask[baseIdx + s] = stores[s].FullFieldMask;
        }
    }

    public void Clear()
    {
        if (Count == 0)
        {
            return;
        }

        Array.Fill(_hashKeys, -1);
        Array.Fill(_hashDense, -1);
        Array.Clear(ObjectState, 0, Count);
        Array.Clear(ObjectInFlightCount, 0, Count);
        Array.Clear(LastRelevantFrame, 0, Count);
        Array.Clear(StateEnteredTick, 0, Count);
        Array.Clear(DirtySinceTick, 0, Count);
        Array.Clear(PendingDirtyMask, 0, Count * _componentCount);
        Array.Clear(LastSeenVersion, 0, Count * _componentCount);
        Count = 0;
        _evictionCursor = 0;
    }

    private void InsertHash(int key, int denseIdx)
    {
        int slot = Hash(key) & _hashMask;
        while (_hashKeys[slot] != -1)
        {
            slot = (slot + 1) & _hashMask;
        }

        _hashKeys[slot] = key;
        _hashDense[slot] = denseIdx;
    }

    private void UpdateHash(int key, int newDenseIdx)
    {
        int slot = Hash(key) & _hashMask;
        while (_hashKeys[slot] != key)
        {
            slot = (slot + 1) & _hashMask;
        }

        _hashDense[slot] = newDenseIdx;
    }

    private void RemoveHash(int key)
    {
        int slot = Hash(key) & _hashMask;
        while (_hashKeys[slot] != key)
        {
            if (_hashKeys[slot] == -1)
            {
                return;
            }

            slot = (slot + 1) & _hashMask;
        }

        int next = (slot + 1) & _hashMask;
        while (_hashKeys[next] != -1)
        {
            int ideal = Hash(_hashKeys[next]) & _hashMask;
            bool shouldMove = next > slot
                ? (ideal <= slot || ideal > next)
                : (ideal <= slot && ideal > next);
            if (shouldMove)
            {
                _hashKeys[slot] = _hashKeys[next];
                _hashDense[slot] = _hashDense[next];
                slot = next;
            }

            next = (next + 1) & _hashMask;
        }

        _hashKeys[slot] = -1;
        _hashDense[slot] = -1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Hash(int key) => unchecked((int)((uint)key * 2654435761u));
}
