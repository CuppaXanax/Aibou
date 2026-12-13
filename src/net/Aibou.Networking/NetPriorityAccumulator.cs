using System.Runtime.CompilerServices;

namespace Aibou.Networking;

/// <summary>
/// Maintains per-connection sparse priority accumulators (<c>acc[obj] += basePriority * distanceFalloff * ownerBoost</c>, reset to 0 on send for anti-starvation), allocation-free partial top-K selection into caller <see cref="Span{T}"/>, and <see cref="ObjectCountLimiter"/> enforcement.
/// </summary>
public sealed class NetPriorityAccumulator
{
    private readonly ConnectionPriorityTable[] _connections;
    private int _objectCountLimiter = int.MaxValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetPriorityAccumulator"/> class.
    /// </summary>
    /// <param name="maxConnections">The maximum number of concurrent connection slots.</param>
    /// <param name="maxTrackedPerConnection">The maximum number of in-scope objects tracked per connection. Defaults to 1024.</param>
    /// <param name="objectCountLimiter">Optional hard cap on objects selected per packet. Defaults to <see cref="int.MaxValue"/> (unlimited).</param>
    public NetPriorityAccumulator(
        int maxConnections,
        int maxTrackedPerConnection = 1024,
        int objectCountLimiter = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxConnections);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxTrackedPerConnection);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(objectCountLimiter);

        MaxConnections = maxConnections;
        MaxTrackedPerConnection = maxTrackedPerConnection;
        _objectCountLimiter = objectCountLimiter;

        _connections = new ConnectionPriorityTable[maxConnections];
        for (int i = 0; i < maxConnections; i++)
        {
            _connections[i] = new ConnectionPriorityTable(maxTrackedPerConnection);
        }
    }

    /// <summary>Gets the maximum number of connection slots supported.</summary>
    public int MaxConnections { get; }

    /// <summary>Gets the maximum number of tracked priority entries per connection.</summary>
    public int MaxTrackedPerConnection { get; }

    /// <summary>
    /// Gets or sets the hard cap on the number of objects selected per packet (<c>NetObjectCountLimiter</c>).
    /// </summary>
    public int ObjectCountLimiter
    {
        get => _objectCountLimiter;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _objectCountLimiter = value;
        }
    }

    /// <summary>
    /// Accumulates priority for <paramref name="objectIndex"/> on <paramref name="connectionSlot"/> using <c>basePriority * distanceFalloff * ownerBoost</c>.
    /// </summary>
    /// <param name="connectionSlot">The zero-based connection slot index.</param>
    /// <param name="objectIndex">The zero-based network object index.</param>
    /// <param name="basePriority">The object's base replication priority.</param>
    /// <param name="distanceSquared">The squared XZ distance from the connection's view center.</param>
    /// <param name="viewRadiusSquared">The squared spatial view radius (0 disables distance falloff).</param>
    /// <param name="isOwner">Whether the connection owns this object (applies a 2x owner boost).</param>
    /// <returns>The updated accumulated priority value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Accumulate(
        int connectionSlot,
        int objectIndex,
        float basePriority,
        float distanceSquared,
        float viewRadiusSquared,
        bool isOwner = false)
    {
        if ((uint)connectionSlot >= (uint)_connections.Length)
        {
            return 0f;
        }

        float distanceFalloff = viewRadiusSquared > 0f
            ? System.Math.Clamp(1f / (1f + ((distanceSquared / viewRadiusSquared) * 3f)), 0.05f, 1f)
            : 1f;
        float ownerBoost = isOwner ? 2.0f : 1.0f;
        float delta = basePriority * distanceFalloff * ownerBoost;
        return _connections[connectionSlot].Add(objectIndex, delta);
    }

    /// <summary>
    /// Gets the current accumulated priority for <paramref name="objectIndex"/> on <paramref name="connectionSlot"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float GetPriority(int connectionSlot, int objectIndex)
    {
        if ((uint)connectionSlot >= (uint)_connections.Length)
        {
            return 0f;
        }

        return _connections[connectionSlot].Get(objectIndex);
    }

    /// <summary>
    /// Resets the accumulated priority for <paramref name="objectIndex"/> on <paramref name="connectionSlot"/> to zero after transmission (anti-starvation).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ResetPriority(int connectionSlot, int objectIndex)
    {
        if ((uint)connectionSlot < (uint)_connections.Length)
        {
            _connections[connectionSlot].Reset(objectIndex);
        }
    }

    /// <summary>
    /// Selects up to <c>min(maxCount, ObjectCountLimiter, selectedIndices.Length)</c> highest-priority objects from <paramref name="candidates"/> into <paramref name="selectedIndices"/> in descending priority order without allocating.
    /// </summary>
    /// <param name="connectionSlot">The zero-based connection slot index.</param>
    /// <param name="candidates">The candidate object indices to rank.</param>
    /// <param name="selectedIndices">The destination span receiving selected object indices sorted highest-priority first.</param>
    /// <param name="maxCount">The caller's desired maximum selection count.</param>
    /// <returns>The number of selected object indices written to <paramref name="selectedIndices"/>.</returns>
    public int SelectTopK(
        int connectionSlot,
        ReadOnlySpan<int> candidates,
        Span<int> selectedIndices,
        int maxCount)
    {
        if ((uint)connectionSlot >= (uint)_connections.Length ||
            candidates.IsEmpty ||
            selectedIndices.IsEmpty ||
            maxCount <= 0)
        {
            return 0;
        }

        int k = System.Math.Min(System.Math.Min(maxCount, _objectCountLimiter), System.Math.Min(candidates.Length, selectedIndices.Length));
        if (k <= 0)
        {
            return 0;
        }

        ConnectionPriorityTable table = _connections[connectionSlot];
        float[] scores = table.ScratchScores;
        int limit = System.Math.Min(k, scores.Length);
        int count = 0;

        // Allocation-free insertion-maintained top-K sorted descending by accumulated priority.
        for (int i = 0; i < candidates.Length; i++)
        {
            int obj = candidates[i];
            float score = table.Get(obj);

            if (count < limit)
            {
                int pos = count++;
                while (pos > 0 && scores[pos - 1] < score)
                {
                    scores[pos] = scores[pos - 1];
                    selectedIndices[pos] = selectedIndices[pos - 1];
                    pos--;
                }

                scores[pos] = score;
                selectedIndices[pos] = obj;
            }
            else if (score > scores[limit - 1])
            {
                int pos = limit - 1;
                while (pos > 0 && scores[pos - 1] < score)
                {
                    scores[pos] = scores[pos - 1];
                    selectedIndices[pos] = selectedIndices[pos - 1];
                    pos--;
                }

                scores[pos] = score;
                selectedIndices[pos] = obj;
            }
        }

        return count;
    }

    /// <summary>
    /// Removes <paramref name="objectIndex"/> from <paramref name="connectionSlot"/>'s priority table (e.g., on scope exit).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Remove(int connectionSlot, int objectIndex)
    {
        if ((uint)connectionSlot < (uint)_connections.Length)
        {
            _connections[connectionSlot].Remove(objectIndex);
        }
    }

    /// <summary>
    /// Clears all accumulated priorities for <paramref name="connectionSlot"/>.
    /// </summary>
    public void ClearConnection(int connectionSlot)
    {
        if ((uint)connectionSlot < (uint)_connections.Length)
        {
            _connections[connectionSlot].Clear();
        }
    }

    /// <summary>
    /// Removes <paramref name="objectIndex"/> from all connection priority tables.
    /// </summary>
    public void ClearObject(int objectIndex)
    {
        for (int c = 0; c < _connections.Length; c++)
        {
            _connections[c].Remove(objectIndex);
        }
    }

    private sealed class ConnectionPriorityTable
    {
        private readonly int _hashMask;
        private readonly int _maxLoad;
        private readonly int[] _keys;
        private readonly float[] _values;
        private int _count;
        private int _evictionCursor;

        public readonly float[] ScratchScores;

        public ConnectionPriorityTable(int capacity)
        {
            int hashSize = 1;
            while (hashSize < capacity * 2)
            {
                hashSize <<= 1;
            }

            _hashMask = hashSize - 1;
            _maxLoad = System.Math.Max(1, (int)(hashSize * 0.70f));
            _keys = new int[hashSize];
            _values = new float[hashSize];
            Array.Fill(_keys, -1);

            ScratchScores = new float[capacity];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float Get(int key)
        {
            int slot = Hash(key) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int k = _keys[slot];
                if (k == key)
                {
                    return _values[slot];
                }

                if (k == -1)
                {
                    return 0f;
                }

                slot = (slot + 1) & _hashMask;
            }

            return 0f;
        }

        public float Add(int key, float delta)
        {
            int slot = Hash(key) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int k = _keys[slot];
                if (k == key)
                {
                    float updated = _values[slot] + delta;
                    _values[slot] = updated;
                    return updated;
                }

                if (k == -1)
                {
                    if (_count >= _maxLoad)
                    {
                        EvictLowestPriority();
                        return InsertNew(key, delta);
                    }

                    _keys[slot] = key;
                    _values[slot] = delta;
                    _count++;
                    return delta;
                }

                slot = (slot + 1) & _hashMask;
            }

            EvictLowestPriority();
            return InsertNew(key, delta);
        }

        private float InsertNew(int key, float delta)
        {
            int slot = Hash(key) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int k = _keys[slot];
                if (k == -1)
                {
                    _keys[slot] = key;
                    _values[slot] = delta;
                    _count++;
                    return delta;
                }

                if (k == key)
                {
                    float updated = _values[slot] + delta;
                    _values[slot] = updated;
                    return updated;
                }

                slot = (slot + 1) & _hashMask;
            }

            return delta;
        }

        private void EvictLowestPriority()
        {
            const int MaxSamples = 16;
            int len = _keys.Length;
            int lowestKey = -1;
            float lowestVal = float.PositiveInfinity;
            int sampled = 0;
            int start = _evictionCursor & _hashMask;

            for (int i = 0; i < len && sampled < MaxSamples; i++)
            {
                int slot = (start + i) & _hashMask;
                int k = _keys[slot];
                if (k != -1)
                {
                    sampled++;
                    float v = _values[slot];
                    if (v < lowestVal)
                    {
                        lowestVal = v;
                        lowestKey = k;
                    }
                }
            }

            _evictionCursor = (start + MaxSamples) & _hashMask;
            if (lowestKey != -1)
            {
                Remove(lowestKey);
            }
        }

        public void Reset(int key)
        {
            int slot = Hash(key) & _hashMask;
            for (int probe = 0; probe <= _hashMask; probe++)
            {
                int k = _keys[slot];
                if (k == key)
                {
                    _values[slot] = 0f;
                    return;
                }

                if (k == -1)
                {
                    return;
                }

                slot = (slot + 1) & _hashMask;
            }
        }

        public void Remove(int key)
        {
            int slot = Hash(key) & _hashMask;
            while (_keys[slot] != key)
            {
                if (_keys[slot] == -1)
                {
                    return;
                }

                slot = (slot + 1) & _hashMask;
            }

            int next = (slot + 1) & _hashMask;
            while (_keys[next] != -1)
            {
                int ideal = Hash(_keys[next]) & _hashMask;
                bool shouldMove = next > slot
                    ? (ideal <= slot || ideal > next)
                    : (ideal <= slot && ideal > next);
                if (shouldMove)
                {
                    _keys[slot] = _keys[next];
                    _values[slot] = _values[next];
                    slot = next;
                }

                next = (next + 1) & _hashMask;
            }

            _keys[slot] = -1;
            _values[slot] = 0f;
            _count--;
        }

        public void Clear()
        {
            if (_count == 0)
            {
                return;
            }

            Array.Fill(_keys, -1);
            Array.Clear(_values, 0, _values.Length);
            _count = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int Hash(int key) => unchecked((int)((uint)key * 2654435761u));
    }
}
