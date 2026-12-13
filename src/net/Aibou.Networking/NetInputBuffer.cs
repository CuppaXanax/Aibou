namespace Aibou.Networking;

/// <summary>
/// Fixed-capacity ring buffer of tick-stamped player inputs supporting N-tick redundant packet packing (to mask packet loss) and server-side tick consumption with missing-input repeat fallback and zero steady-state allocations.
/// </summary>
/// <typeparam name="TInput">The unmanaged input command struct type.</typeparam>
public sealed class NetInputBuffer<TInput>
    where TInput : unmanaged, INetInputCommand<TInput>
{
    private readonly int _mask;
    private readonly NetTick[] _ticks;
    private readonly TInput[] _inputs;
    private readonly bool[] _present;

    private TInput _lastConsumed;
    private bool _hasLastConsumed;
    private NetTick _lastConsumedTick;
    private bool _hasLastConsumedTick;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetInputBuffer{TInput}"/> class.
    /// </summary>
    /// <param name="capacity">The power-of-two ring capacity (minimum 8). Defaults to 64.</param>
    public NetInputBuffer(int capacity = 64)
    {
        if (capacity < 8 || (capacity & (capacity - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be a power of two and at least 8.");
        }

        Capacity = capacity;
        _mask = capacity - 1;
        _ticks = new NetTick[capacity];
        _inputs = new TInput[capacity];
        _present = new bool[capacity];
    }

    /// <summary>
    /// Gets the fixed power-of-two capacity of this input ring.
    /// </summary>
    public int Capacity { get; }

    /// <summary>
    /// Gets the most recent <see cref="NetTick"/> recorded into this buffer.
    /// </summary>
    public NetTick LatestTick { get; private set; }

    /// <summary>
    /// Gets a value indicating whether at least one input has been pushed into this buffer.
    /// </summary>
    public bool HasLatestTick { get; private set; }

    /// <summary>
    /// Gets the cumulative number of ticks where an exact matching input was consumed.
    /// </summary>
    public long ConsumedCount { get; private set; }

    /// <summary>
    /// Gets the cumulative number of ticks where the requested input was missing and fallback repetition was used.
    /// </summary>
    public long MissCount { get; private set; }

    /// <summary>
    /// Gets the observed input miss rate in <c>[0.0, 1.0]</c>.
    /// </summary>
    public double MissRate
    {
        get
        {
            long total = ConsumedCount + MissCount;
            return total > 0 ? (double)MissCount / total : 0.0;
        }
    }

    /// <summary>
    /// Records <paramref name="input"/> for <paramref name="tick"/> into the ring buffer.
    /// </summary>
    public void Push(NetTick tick, in TInput input)
    {
        int slot = (int)(tick.Value & (uint)_mask);
        _ticks[slot] = tick;
        _inputs[slot] = input;
        _present[slot] = true;

        if (!HasLatestTick || tick.IsNewerThan(LatestTick))
        {
            LatestTick = tick;
            HasLatestTick = true;
        }
    }

    /// <summary>
    /// Attempts to read the stored input for <paramref name="tick"/> without modifying consumption statistics.
    /// </summary>
    public bool TryGet(NetTick tick, out TInput input)
    {
        int slot = (int)(tick.Value & (uint)_mask);
        if (_present[slot] && _ticks[slot] == tick)
        {
            input = _inputs[slot];
            return true;
        }

        input = default;
        return false;
    }

    /// <summary>
    /// Writes up to <paramref name="redundancyCount"/> recent ticks ending at <paramref name="latestTick"/> into <paramref name="writer"/> so packet loss is masked by redundant history.
    /// </summary>
    /// <param name="writer">The destination bit writer.</param>
    /// <param name="latestTick">The newest input tick to pack.</param>
    /// <param name="redundancyCount">The number of consecutive ticks to pack (1..16). Defaults to 4.</param>
    /// <returns>The number of present input entries written into the packet.</returns>
    public int WriteRedundantPacket(ref NetBitWriter writer, NetTick latestTick, int redundancyCount = 4)
    {
        int count = System.Math.Clamp(redundancyCount, 1, System.Math.Min(16, Capacity));
        writer.WriteUInt32(latestTick.Value);
        writer.WriteByte((byte)count);

        int written = 0;
        for (int i = 0; i < count; i++)
        {
            var tick = new NetTick(unchecked(latestTick.Value - (uint)i));
            if (TryGet(tick, out TInput cmd))
            {
                writer.WriteBool(true);
                TInput.Write(ref writer, in cmd);
                written++;
            }
            else
            {
                writer.WriteBool(false);
            }
        }

        return written;
    }

    /// <summary>
    /// Reads a redundant input packet from <paramref name="reader"/> and inserts any unseen ticks into this buffer (deduplicating by <see cref="NetTick"/>).
    /// When <see cref="TryConsume"/> has already established a server tick, only ticks strictly within <c>(lastConsumedTick, lastConsumedTick + Capacity)</c> are accepted.
    /// </summary>
    /// <param name="reader">The source bit reader.</param>
    /// <returns>The number of newly inserted input entries, or 0 if the packet was malformed.</returns>
    public int ReadRedundantPacket(ref NetBitReader reader)
    {
        return ReadRedundantPacketCore(ref reader, _hasLastConsumedTick, _lastConsumedTick);
    }

    /// <summary>
    /// Reads a redundant input packet from <paramref name="reader"/> on the server and inserts only unseen ticks strictly within <c>(currentServerTick, currentServerTick + Capacity)</c>, rejecting stale or far-future malicious ticks.
    /// </summary>
    /// <param name="reader">The source bit reader.</param>
    /// <param name="currentServerTick">The authoritative current server tick used to bound accepted input ticks.</param>
    /// <returns>The number of newly inserted input entries, or 0 if the packet was malformed or out of window.</returns>
    public int ReadRedundantPacket(ref NetBitReader reader, NetTick currentServerTick)
    {
        return ReadRedundantPacketCore(ref reader, enforceWindow: true, currentServerTick);
    }

    private int ReadRedundantPacketCore(ref NetBitReader reader, bool enforceWindow, NetTick serverTick)
    {
        if (!reader.TryReadUInt32(out uint latestRaw) || !reader.TryReadByte(out byte count))
        {
            return 0;
        }

        if (count == 0 || count > 16)
        {
            reader.SetError();
            return 0;
        }

        int inserted = 0;
        for (int i = 0; i < count; i++)
        {
            if (!reader.TryReadBool(out bool present))
            {
                return inserted;
            }

            if (!present)
            {
                continue;
            }

            if (!TInput.TryRead(ref reader, out TInput cmd))
            {
                return inserted;
            }

            var tick = new NetTick(unchecked(latestRaw - (uint)i));
            if (enforceWindow)
            {
                int delta = tick.Difference(serverTick);
                if (delta <= 0 || delta >= Capacity)
                {
                    continue;
                }
            }

            int slot = (int)(tick.Value & (uint)_mask);
            if (!_present[slot] || _ticks[slot] != tick)
            {
                // Avoid overwriting a strictly newer tick with a stale old packet.
                if (!_present[slot] || tick.IsNewerThan(_ticks[slot]))
                {
                    Push(tick, in cmd);
                    inserted++;
                }
            }
        }

        return inserted;
    }

    /// <summary>
    /// Consumes the input for <paramref name="tick"/> on the server.
    /// If the input for <paramref name="tick"/> is missing, repeats the last consumed input (or default if none) and increments <see cref="MissCount"/>.
    /// </summary>
    /// <param name="tick">The server simulation tick being executed.</param>
    /// <param name="input">Receives the exact input when present, or the repeated fallback input when missing.</param>
    /// <returns><see langword="true"/> if an exact input for <paramref name="tick"/> was found; <see langword="false"/> if fallback repetition was used.</returns>
    public bool TryConsume(NetTick tick, out TInput input)
    {
        _lastConsumedTick = tick;
        _hasLastConsumedTick = true;

        int slot = (int)(tick.Value & (uint)_mask);
        if (_present[slot] && _ticks[slot] == tick)
        {
            input = _inputs[slot];
            _lastConsumed = input;
            _hasLastConsumed = true;
            ConsumedCount++;
            return true;
        }

        MissCount++;
        input = _hasLastConsumed ? _lastConsumed : default;
        return false;
    }

    /// <summary>
    /// Counts how many future input ticks strictly newer than <paramref name="currentServerTick"/> are currently buffered.
    /// </summary>
    public int GetBufferedDepth(NetTick currentServerTick)
    {
        if (!HasLatestTick)
        {
            return 0;
        }

        int ahead = LatestTick.Difference(currentServerTick);
        if (ahead <= 0)
        {
            return 0;
        }

        int maxCheck = System.Math.Min(ahead, Capacity);
        int buffered = 0;
        for (int i = 1; i <= maxCheck; i++)
        {
            var tick = currentServerTick.Add((uint)i);
            int slot = (int)(tick.Value & (uint)_mask);
            if (_present[slot] && _ticks[slot] == tick)
            {
                buffered++;
            }
        }

        return buffered;
    }

    /// <summary>
    /// Clears all buffered inputs and resets statistics.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_present);
        Array.Clear(_ticks);
        Array.Clear(_inputs);
        LatestTick = default;
        HasLatestTick = false;
        _lastConsumed = default;
        _hasLastConsumed = false;
        _lastConsumedTick = default;
        _hasLastConsumedTick = false;
        ConsumedCount = 0;
        MissCount = 0;
    }
}
