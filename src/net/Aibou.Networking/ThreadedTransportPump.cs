using System.Threading;
using Aibou.Core.Memory;

namespace Aibou.Networking;

/// <summary>
/// Optional desktop threaded I/O decorator over <see cref="INetTransport"/> that pumps inbound and outbound packets on a dedicated background thread via lock-free <see cref="SpscRing{T}"/> queues with zero steady-state allocations.
/// Automatically falls back to inline single-threaded delegation on browser platforms where background threads are unavailable.
/// </summary>
public sealed class ThreadedTransportPump : INetTransport
{
    private readonly INetTransport _inner;
    private readonly bool _ownsInner;
    private readonly SpscRing<NetTransportEvent>? _rxRing;
    private readonly SpscRing<OutboundPacket>? _txRing;
    private readonly AutoResetEvent? _txSignal;
    private readonly Thread? _ioThread;
    private volatile bool _running;
    private long _droppedUnreliableCount;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ThreadedTransportPump"/> class wrapping <paramref name="inner"/>.
    /// </summary>
    /// <param name="inner">The underlying <see cref="INetTransport"/> to pump.</param>
    /// <param name="ringCapacity">The power-of-two capacity of each SPSC ring queue. Defaults to 4096.</param>
    /// <param name="ownsInner">Whether disposing this decorator also disposes <paramref name="inner"/>. Defaults to <see langword="true"/>.</param>
    public ThreadedTransportPump(INetTransport inner, int ringCapacity = 4096, bool ownsInner = true)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _ownsInner = ownsInner;

        if (!OperatingSystem.IsBrowser())
        {
            IsThreaded = true;
            _rxRing = new SpscRing<NetTransportEvent>(ringCapacity);
            _txRing = new SpscRing<OutboundPacket>(ringCapacity);
            _txSignal = new AutoResetEvent(false);
            _running = true;
            _ioThread = new Thread(PumpLoop)
            {
                Name = "Aibou.NetTransportPump",
                IsBackground = true
            };
            _ioThread.Start();
        }
    }

    /// <summary>
    /// Gets a value indicating whether background I/O threading is active (always <see langword="false"/> on browser platforms).
    /// </summary>
    public bool IsThreaded { get; }

    /// <summary>
    /// Gets the total number of inbound <see cref="NetChannelKind.Unreliable"/> packets dropped because the receive ring was full.
    /// Lifecycle and control/reliable events are never dropped while running.
    /// </summary>
    public long DroppedUnreliableCount => Interlocked.Read(ref _droppedUnreliableCount);

    /// <inheritdoc />
    public bool IsServer => _inner.IsServer;

    /// <inheritdoc />
    public PacketBufferPool BufferPool => _inner.BufferPool;

    /// <inheritdoc />
    public bool TryPollEvent(out NetTransportEvent transportEvent)
    {
        if (_disposed)
        {
            transportEvent = default;
            return false;
        }

        if (!IsThreaded)
        {
            return _inner.TryPollEvent(out transportEvent);
        }

        return _rxRing!.TryDequeue(out transportEvent);
    }

    /// <inheritdoc />
    public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
    {
        if (_disposed)
        {
            return false;
        }

        if (!IsThreaded)
        {
            return _inner.TrySend(connectionId, channel, payload);
        }

        PacketBufferPool pool = _inner.BufferPool;
        if (payload.Length > pool.BufferSize || !pool.TryRent(out PacketBuffer buffer))
        {
            return false;
        }

        payload.CopyTo(buffer.BufferSpan);
        buffer = buffer.WithLength(payload.Length);

        if (!_txRing!.TryEnqueue(new OutboundPacket(connectionId, channel, buffer)))
        {
            buffer.Release();
            return false;
        }

        _txSignal!.Set();
        return true;
    }

    /// <inheritdoc />
    public void Disconnect(NetConnectionId connectionId)
    {
        if (_disposed)
        {
            return;
        }

        if (!IsThreaded)
        {
            _inner.Disconnect(connectionId);
            return;
        }

        _txRing!.TryEnqueue(new OutboundPacket(connectionId, NetChannelKind.Control, default, isDisconnect: true));
        _txSignal!.Set();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _running = false;
        _txSignal?.Set();
        bool joined = _ioThread is null || _ioThread.Join(TimeSpan.FromSeconds(2));

        if (!joined)
        {
            return;
        }

        _txSignal?.Dispose();

        if (_rxRing is not null)
        {
            while (_rxRing.TryDequeue(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    ev.Packet.Release();
                }
            }
        }

        if (_txRing is not null)
        {
            while (_txRing.TryDequeue(out OutboundPacket pkt))
            {
                if (!pkt.IsDisconnect)
                {
                    pkt.Buffer.Release();
                }
            }
        }

        if (_ownsInner)
        {
            _inner.Dispose();
        }
    }

    private void PumpLoop()
    {
        SpscRing<NetTransportEvent> rx = _rxRing!;
        SpscRing<OutboundPacket> tx = _txRing!;
        AutoResetEvent signal = _txSignal!;

        while (_running)
        {
#pragma warning disable CA1031 // Background I/O thread must catch transport faults to avoid crashing the process.
            try
            {
                bool didWork = false;

                while (tx.TryDequeue(out OutboundPacket pkt))
                {
                    didWork = true;
                    if (pkt.IsDisconnect)
                    {
                        _inner.Disconnect(pkt.ConnectionId);
                    }
                    else
                    {
                        try
                        {
                            _inner.TrySend(pkt.ConnectionId, pkt.Channel, pkt.Buffer.Payload);
                        }
                        finally
                        {
                            pkt.Buffer.Release();
                        }
                    }
                }

                while (_inner.TryPollEvent(out NetTransportEvent ev))
                {
                    didWork = true;
                    bool isDroppable = ev.Kind == NetTransportEventKind.Data &&
                        ev.Channel == NetChannelKind.Unreliable;

                    if (isDroppable)
                    {
                        if (!rx.TryEnqueue(ev))
                        {
                            ev.Packet.Release();
                            Interlocked.Increment(ref _droppedUnreliableCount);
                        }
                    }
                    else
                    {
                        while (!rx.TryEnqueue(ev))
                        {
                            if (!_running)
                            {
                                if (ev.Kind == NetTransportEventKind.Data)
                                {
                                    ev.Packet.Release();
                                }

                                return;
                            }

                            Thread.Yield();
                        }
                    }
                }

                if (!didWork)
                {
                    signal.WaitOne(1);
                }
            }
            catch (Exception)
            {
                if (!_running)
                {
                    return;
                }

                Thread.Yield();
            }
#pragma warning restore CA1031
        }
    }

    private readonly struct OutboundPacket(
        NetConnectionId connectionId,
        NetChannelKind channel,
        PacketBuffer buffer,
        bool isDisconnect = false)
    {
        public readonly NetConnectionId ConnectionId = connectionId;
        public readonly NetChannelKind Channel = channel;
        public readonly PacketBuffer Buffer = buffer;
        public readonly bool IsDisconnect = isDisconnect;
    }
}
