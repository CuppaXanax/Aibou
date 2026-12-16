namespace Aibou.Networking;

/// <summary>
/// Simulates deterministic packet loss, one-way latency, jitter, and packet reordering over preallocated slots with zero steady-state managed allocations.
/// </summary>
public sealed class NetConditioner : IDisposable
{
    private readonly DelayedPacket[] _slots;
    private float _packetLoss;
    private float _latencyMs;
    private float _jitterMs;
    private float _reorderChance;
    private ulong _rngState;
    private ulong _nextEnqueueOrder;
    private int _activeCount;
    private double _currentTimeSeconds;
    private double _lastScheduledDeliverAt;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetConditioner"/> class.
    /// </summary>
    /// <param name="options">The impairment configuration.</param>
    /// <param name="capacity">The maximum number of simultaneously delayed packets held in flight.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is less than or equal to zero.</exception>
    public NetConditioner(NetConditionerOptions options, int capacity = 2048)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        _packetLoss = System.Math.Clamp(options.PacketLoss, 0f, 1f);
        _latencyMs = System.Math.Max(0f, options.LatencyMs);
        _jitterMs = System.Math.Max(0f, options.JitterMs);
        _reorderChance = System.Math.Clamp(options.ReorderChance, 0f, 1f);
        _rngState = unchecked((ulong)(uint)options.Seed) | 0x9E37_79B9_7F4A_7C15UL;
        _slots = new DelayedPacket[capacity];
    }

    /// <summary>
    /// Gets the current simulated conditioner time in seconds.
    /// </summary>
    public double CurrentTimeSeconds => _currentTimeSeconds;

    /// <summary>
    /// Gets the number of packets currently delayed in flight.
    /// </summary>
    public int InFlightCount => _activeCount;

    /// <summary>
    /// Gets the total number of packets dropped by simulated loss or queue overflow.
    /// </summary>
    public long DroppedPacketCount { get; private set; }

    /// <summary>
    /// Updates the impairment parameters applied to subsequently enqueued packets without resetting the clock or PRNG state.
    /// </summary>
    /// <param name="options">The updated impairment configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public void UpdateOptions(NetConditionerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _packetLoss = System.Math.Clamp(options.PacketLoss, 0f, 1f);
        _latencyMs = System.Math.Max(0f, options.LatencyMs);
        _jitterMs = System.Math.Max(0f, options.JitterMs);
        _reorderChance = System.Math.Clamp(options.ReorderChance, 0f, 1f);
    }

    /// <summary>
    /// Advances the internal conditioner clock by <paramref name="deltaTimeSeconds"/>.
    /// </summary>
    /// <param name="deltaTimeSeconds">The elapsed time in seconds.</param>
    [Aibou.Core.Diagnostics.Deterministic, Aibou.Core.Diagnostics.AllocationFree]
    public void Advance(double deltaTimeSeconds)
    {
        if (deltaTimeSeconds > 0.0)
        {
            _currentTimeSeconds += deltaTimeSeconds;
        }
    }

    /// <summary>
    /// Submits a pooled packet to the conditioner. Dropped packets are immediately returned to their owning <see cref="PacketBufferPool"/>.
    /// </summary>
    /// <param name="connectionId">The connection associated with the packet.</param>
    /// <param name="channel">The delivery channel.</param>
    /// <param name="packet">The rented packet buffer whose ownership transfers to the conditioner.</param>
    /// <returns><see langword="true"/> if the packet was scheduled for delivery; <see langword="false"/> if dropped.</returns>
    [Aibou.Core.Diagnostics.Deterministic, Aibou.Core.Diagnostics.AllocationFree]
    public bool Enqueue(NetConnectionId connectionId, NetChannelKind channel, PacketBuffer packet)
    {
        if (_packetLoss > 0f && NextUnitFloat() < _packetLoss)
        {
            packet.Release();
            DroppedPacketCount++;
            return false;
        }

        if (_activeCount >= _slots.Length)
        {
            packet.Release();
            DroppedPacketCount++;
            return false;
        }

        double delayMs = _latencyMs;
        if (_jitterMs > 0f)
        {
            delayMs += (NextUnitFloat() * 2.0 - 1.0) * _jitterMs;
        }

        if (_reorderChance > 0f && NextUnitFloat() < _reorderChance)
        {
            double extraMs = System.Math.Max(20.0, _jitterMs * 1.5);
            delayMs += NextUnitFloat() * extraMs;
        }

        if (delayMs < 0.0)
        {
            delayMs = 0.0;
        }

        double deliverAt = _currentTimeSeconds + delayMs * 0.001;
        if (_reorderChance == 0f)
        {
            if (deliverAt < _lastScheduledDeliverAt)
            {
                deliverAt = _lastScheduledDeliverAt;
            }
            _lastScheduledDeliverAt = deliverAt;
        }

        _slots[_activeCount++] = new DelayedPacket(
            deliverAt,
            _nextEnqueueOrder++,
            connectionId,
            channel,
            packet);
        return true;
    }

    /// <summary>
    /// Attempts to dequeue the earliest packet whose scheduled delivery time has elapsed.
    /// </summary>
    /// <param name="transportEvent">When this method returns, contains the ready <see cref="NetTransportEvent"/> if one is available; otherwise, default.</param>
    /// <returns><see langword="true"/> if a packet was ready and dequeued; otherwise, <see langword="false"/>.</returns>
    [Aibou.Core.Diagnostics.Deterministic, Aibou.Core.Diagnostics.AllocationFree]
    public bool TryDequeueReady(out NetTransportEvent transportEvent)
    {
        int bestIndex = -1;
        double bestTime = double.PositiveInfinity;
        ulong bestOrder = ulong.MaxValue;

        for (int i = 0; i < _activeCount; i++)
        {
            double t = _slots[i].DeliverAtSeconds;
            if (t <= _currentTimeSeconds)
            {
                ulong order = _slots[i].EnqueueOrder;
                if (bestIndex < 0 || t < bestTime || (t == bestTime && order < bestOrder))
                {
                    bestIndex = i;
                    bestTime = t;
                    bestOrder = order;
                }
            }
        }

        if (bestIndex >= 0)
        {
            DelayedPacket ready = _slots[bestIndex];
            int last = --_activeCount;
            if (bestIndex != last)
            {
                _slots[bestIndex] = _slots[last];
            }
            _slots[last] = default;

            transportEvent = new NetTransportEvent(
                NetTransportEventKind.Data,
                ready.ConnectionId,
                ready.Channel,
                ready.Packet);
            return true;
        }

        transportEvent = default;
        return false;
    }

    /// <summary>
    /// Releases all currently delayed packets back to their owning <see cref="PacketBufferPool"/>.
    /// </summary>
    public void Clear()
    {
        for (int i = 0; i < _activeCount; i++)
        {
            _slots[i].Packet.Release();
            _slots[i] = default;
        }

        _activeCount = 0;
        _lastScheduledDeliverAt = 0.0;
    }

    /// <inheritdoc />
    public void Dispose() => Clear();

    private float NextUnitFloat()
    {
        // Deterministic xorshift64* generator (0 B allocation).
        ulong x = _rngState;
        x ^= x >> 12;
        x ^= x << 25;
        x ^= x >> 27;
        _rngState = x;
        ulong value = unchecked(x * 0x2545_F491_4F6C_DD1DUL);
        return (value >> 40) * (1.0f / 16777216.0f);
    }

    private readonly struct DelayedPacket(double deliverAtSeconds, ulong enqueueOrder, NetConnectionId connectionId, NetChannelKind channel, PacketBuffer packet)
    {
        public readonly double DeliverAtSeconds = deliverAtSeconds;
        public readonly ulong EnqueueOrder = enqueueOrder;
        public readonly NetConnectionId ConnectionId = connectionId;
        public readonly NetChannelKind Channel = channel;
        public readonly PacketBuffer Packet = packet;
    }
}
