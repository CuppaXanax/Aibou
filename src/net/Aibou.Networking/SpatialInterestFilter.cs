using System.Runtime.CompilerServices;

namespace Aibou.Networking;

/// <summary>
/// Implements <see cref="INetInterestFilter"/> over a <see cref="SpatialInterestGrid"/> with per-connection sparse hysteresis (<see cref="FrameCountBeforeCulling"/> writes after leaving range) to eliminate spawn/despawn border flicker with zero steady-state allocations.
/// </summary>
public sealed class SpatialInterestFilter : INetInterestFilter
{
    private readonly ConnectionHysteresis[] _connections;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpatialInterestFilter"/> class.
    /// </summary>
    /// <param name="grid">The backing <see cref="SpatialInterestGrid"/>.</param>
    /// <param name="maxConnections">The maximum number of concurrent connection slots.</param>
    /// <param name="frameCountBeforeCulling">The number of write frames an object remains relevant after leaving spatial range. Defaults to 4.</param>
    /// <param name="maxTrackedPerConnection">The maximum number of hysteresis entries tracked per connection. Defaults to 1024.</param>
    public SpatialInterestFilter(
        SpatialInterestGrid grid,
        int maxConnections,
        int frameCountBeforeCulling = 4,
        int maxTrackedPerConnection = 1024)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCountBeforeCulling);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTrackedPerConnection);

        Grid = grid;
        MaxConnections = maxConnections;
        FrameCountBeforeCulling = frameCountBeforeCulling;
        MaxTrackedPerConnection = maxTrackedPerConnection;

        _connections = new ConnectionHysteresis[maxConnections];
        for (int i = 0; i < maxConnections; i++)
        {
            _connections[i] = new ConnectionHysteresis(maxTrackedPerConnection);
        }
    }

    /// <summary>Gets the backing <see cref="SpatialInterestGrid"/>.</summary>
    public SpatialInterestGrid Grid { get; }

    /// <summary>Gets the maximum number of connection slots supported.</summary>
    public int MaxConnections { get; }

    /// <summary>Gets or sets the number of write frames an object remains relevant after leaving view range before culling. Defaults to 4.</summary>
    public int FrameCountBeforeCulling { get; set; }

    /// <summary>Gets the maximum number of hysteresis-tracked objects per connection.</summary>
    public int MaxTrackedPerConnection { get; }

    /// <inheritdoc />
    public void AdvanceWriteFrame(int connectionSlot)
    {
        if ((uint)connectionSlot < (uint)_connections.Length)
        {
            _connections[connectionSlot].CurrentFrame++;
        }
    }

    /// <inheritdoc />
    public bool EvaluateRelevancy(
        int connectionSlot,
        in NetConnectionView view,
        int objectIndex,
        NetInterestPolicy policy,
        NetConnectionId ownerConnectionId,
        uint objectTeamMask)
    {
        switch (policy)
        {
            case NetInterestPolicy.AlwaysRelevant:
                return true;

            case NetInterestPolicy.OwnerOnly:
                return ownerConnectionId.IsValid && ownerConnectionId == view.ConnectionId;

            case NetInterestPolicy.TeamMask:
                return (view.TeamMask & objectTeamMask) != 0u;

            case NetInterestPolicy.Spatial:
                return EvaluateSpatial(connectionSlot, in view, objectIndex);

            default:
                return false;
        }
    }

    /// <summary>
    /// Gathers all spatially relevant objects for <paramref name="connectionSlot"/> around <paramref name="view"/> into <paramref name="results"/>, automatically applying border hysteresis and appending <paramref name="alwaysRelevantObjects"/> without allocating.
    /// </summary>
    /// <param name="connectionSlot">The zero-based connection slot index.</param>
    /// <param name="view">The connection's spatial view.</param>
    /// <param name="results">The destination span receiving relevant object indices.</param>
    /// <param name="alwaysRelevantObjects">Optional span of always-relevant object indices to include.</param>
    /// <returns>The total number of relevant object indices written to <paramref name="results"/>.</returns>
    public int GatherRelevantObjects(
        int connectionSlot,
        in NetConnectionView view,
        Span<int> results,
        ReadOnlySpan<int> alwaysRelevantObjects = default)
    {
        if ((uint)connectionSlot >= (uint)_connections.Length || results.IsEmpty)
        {
            return 0;
        }

        ConnectionHysteresis state = _connections[connectionSlot];
        state.CurrentFrame++;
        uint frame = state.CurrentFrame;
        int hysteresis = FrameCountBeforeCulling;

        int written = 0;

        // Write AlwaysRelevant objects FIRST so they are never silently dropped when results is full.
        for (int i = 0; i < alwaysRelevantObjects.Length && written < results.Length; i++)
        {
            int obj = alwaysRelevantObjects[i];
            bool dup = false;
            for (int j = 0; j < written; j++)
            {
                if (results[j] == obj)
                {
                    dup = true;
                    break;
                }
            }

            if (!dup)
            {
                results[written++] = obj;
            }
        }

        int alwaysCount = written;
        if (written < results.Length)
        {
            int spatialCount = Grid.QueryRadius(view.ViewX, view.ViewZ, view.ViewRadius, results[written..]);
            for (int i = 0; i < spatialCount; i++)
            {
                int obj = results[alwaysCount + i];
                state.TouchInRange(obj, frame, hysteresis);

                bool inAlways = false;
                for (int j = 0; j < alwaysCount; j++)
                {
                    if (results[j] == obj)
                    {
                        inAlways = true;
                        break;
                    }
                }

                if (!inAlways)
                {
                    results[written++] = obj;
                }
            }
        }

        // Walk sparse hysteresis entries that were NOT seen in-range on this frame.
        for (int i = state.Count - 1; i >= 0; i--)
        {
            if (state.LastSeenFrames[i] == frame)
            {
                continue;
            }

            if (state.RemainingFrames[i] > 0)
            {
                state.RemainingFrames[i]--;
                state.LastEvaluatedFrames[i] = frame;
                int obj = state.ObjectIndices[i];
                if (written < results.Length)
                {
                    bool inAlways = false;
                    for (int j = 0; j < alwaysCount; j++)
                    {
                        if (results[j] == obj)
                        {
                            inAlways = true;
                            break;
                        }
                    }

                    if (!inAlways)
                    {
                        results[written++] = obj;
                    }
                }
            }
            else
            {
                state.RemoveAtDense(i);
            }
        }

        return written;
    }

    /// <inheritdoc />
    public void ClearConnection(int connectionSlot)
    {
        if ((uint)connectionSlot < (uint)_connections.Length)
        {
            _connections[connectionSlot].Clear();
        }
    }

    /// <inheritdoc />
    public void ClearObject(int objectIndex)
    {
        for (int c = 0; c < _connections.Length; c++)
        {
            _connections[c].Remove(objectIndex);
        }
    }

    private bool EvaluateSpatial(int connectionSlot, in NetConnectionView view, int objectIndex)
    {
        if ((uint)connectionSlot >= (uint)_connections.Length)
        {
            return false;
        }

        ConnectionHysteresis state = _connections[connectionSlot];
        uint frame = state.CurrentFrame;

        bool inRange = false;
        if (Grid.TryGetPosition(objectIndex, out float ox, out float oz))
        {
            float dx = ox - view.ViewX;
            float dz = oz - view.ViewZ;
            float r = view.ViewRadius;
            inRange = r >= 0f && ((dx * dx) + (dz * dz)) <= (r * r);
        }

        if (inRange)
        {
            state.TouchInRange(objectIndex, frame, FrameCountBeforeCulling);
            return true;
        }

        int denseIdx = state.FindDenseIndex(objectIndex);
        if (denseIdx < 0)
        {
            return false;
        }

        if (state.LastEvaluatedFrames[denseIdx] == frame)
        {
            return state.RemainingFrames[denseIdx] > 0;
        }

        state.LastEvaluatedFrames[denseIdx] = frame;
        if (state.RemainingFrames[denseIdx] > 0)
        {
            state.RemainingFrames[denseIdx]--;
            return true;
        }

        state.RemoveAtDense(denseIdx);
        return false;
    }

    private sealed class ConnectionHysteresis
    {
        private readonly int _capacity;
        private readonly int _hashMask;
        private readonly int[] _hashKeys;
        private readonly int[] _hashDenseIndex;
        private int _evictionCursor;

        public readonly int[] ObjectIndices;
        public readonly int[] RemainingFrames;
        public readonly uint[] LastSeenFrames;
        public readonly uint[] LastEvaluatedFrames;
        public int Count;
        public uint CurrentFrame = 1;

        public ConnectionHysteresis(int capacity)
        {
            _capacity = capacity;
            int hashSize = 1;
            while (hashSize < capacity * 2)
            {
                hashSize <<= 1;
            }

            _hashMask = hashSize - 1;
            _hashKeys = new int[hashSize];
            _hashDenseIndex = new int[hashSize];
            Array.Fill(_hashKeys, -1);
            Array.Fill(_hashDenseIndex, -1);

            ObjectIndices = new int[capacity];
            RemainingFrames = new int[capacity];
            LastSeenFrames = new uint[capacity];
            LastEvaluatedFrames = new uint[capacity];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int FindDenseIndex(int objectIndex)
        {
            int slot = Hash(objectIndex) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int key = _hashKeys[slot];
                if (key == objectIndex)
                {
                    return _hashDenseIndex[slot];
                }

                if (key == -1)
                {
                    return -1;
                }

                slot = (slot + 1) & _hashMask;
            }

            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool ContainsSeenOnFrame(int objectIndex, uint frame)
        {
            int idx = FindDenseIndex(objectIndex);
            return idx >= 0 && LastSeenFrames[idx] == frame;
        }

        public void TouchInRange(int objectIndex, uint frame, int hysteresisFrames)
        {
            int idx = FindDenseIndex(objectIndex);
            if (idx >= 0)
            {
                RemainingFrames[idx] = hysteresisFrames;
                LastSeenFrames[idx] = frame;
                LastEvaluatedFrames[idx] = frame;
                return;
            }

            if (Count >= _capacity)
            {
                int evictIdx = _evictionCursor % Count;
                _evictionCursor = (evictIdx + 1) % _capacity;
                RemoveAtDense(evictIdx);
            }

            int denseIdx = Count++;
            ObjectIndices[denseIdx] = objectIndex;
            RemainingFrames[denseIdx] = hysteresisFrames;
            LastSeenFrames[denseIdx] = frame;
            LastEvaluatedFrames[denseIdx] = frame;
            InsertHash(objectIndex, denseIdx);
        }

        public void Remove(int objectIndex)
        {
            int denseIdx = FindDenseIndex(objectIndex);
            if (denseIdx >= 0)
            {
                RemoveAtDense(denseIdx);
            }
        }

        public void RemoveAtDense(int denseIdx)
        {
            int removedKey = ObjectIndices[denseIdx];
            RemoveHash(removedKey);

            int lastIdx = --Count;
            if (denseIdx != lastIdx)
            {
                int movedKey = ObjectIndices[lastIdx];
                ObjectIndices[denseIdx] = movedKey;
                RemainingFrames[denseIdx] = RemainingFrames[lastIdx];
                LastSeenFrames[denseIdx] = LastSeenFrames[lastIdx];
                LastEvaluatedFrames[denseIdx] = LastEvaluatedFrames[lastIdx];
                UpdateHash(movedKey, denseIdx);
            }
        }

        public void Clear()
        {
            if (Count == 0)
            {
                return;
            }

            Array.Fill(_hashKeys, -1);
            Array.Fill(_hashDenseIndex, -1);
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
            _hashDenseIndex[slot] = denseIdx;
        }

        private void UpdateHash(int key, int newDenseIdx)
        {
            int slot = Hash(key) & _hashMask;
            while (_hashKeys[slot] != key)
            {
                slot = (slot + 1) & _hashMask;
            }

            _hashDenseIndex[slot] = newDenseIdx;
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

            // Backward-shift deletion keeps probe chains valid without tombstones.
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
                    _hashDenseIndex[slot] = _hashDenseIndex[next];
                    slot = next;
                }

                next = (next + 1) & _hashMask;
            }

            _hashKeys[slot] = -1;
            _hashDenseIndex[slot] = -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash(int key) => unchecked((int)((uint)key * 2654435761u));
    }
}
