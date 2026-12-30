namespace Aibou.World;

/// <summary>
/// Provides a thread-safe, zero-allocation gameplay signal bus with one-frame deterministic delivery and entity-to-entity connection routing.
/// </summary>
public sealed class SignalBus
{
    private const int PendingCapacity = 4096;
    private const int DeliveredCapacity = 4096;
    private const int DelayedCapacity = 1024;

    private readonly Signal[] _pending = new Signal[PendingCapacity];
    private readonly Signal[] _delivered = new Signal[DeliveredCapacity];
    private readonly DelayedSignal[] _delayed = new DelayedSignal[DelayedCapacity];
    private readonly List<Connection> _connections = [];

    private int _pendingCount;
    private int _deliveredCount;
    private int _delayedCount;
    private int _droppedCount;

    /// <summary>
    /// Gets the signals delivered for the current frame. Valid for the entire frame duration.
    /// </summary>
    public ReadOnlySpan<Signal> Delivered => _delivered.AsSpan(0, _deliveredCount);

    /// <summary>
    /// Gets the cumulative number of signals dropped due to buffer capacity overflow.
    /// </summary>
    public int DroppedCount => Volatile.Read(ref _droppedCount);

    /// <summary>
    /// Enqueues a signal for deterministic delivery at the start of the next frame. Thread-safe and non-allocating.
    /// When <see cref="Signal.Target"/> is invalid, the signal is routed through registered connections from <see cref="Signal.Source"/> matching <see cref="Signal.Id"/>.
    /// </summary>
    public void Emit(in Signal signal)
    {
        if (SystemOutput.Current is { } output && ReferenceEquals(output.World.Signals, this))
        {
            output.Add(signal);
            return;
        }
        int slot = Interlocked.Increment(ref _pendingCount) - 1;
        if ((uint)slot >= PendingCapacity)
        {
            Interlocked.Increment(ref _droppedCount);
            return;
        }
        _pending[slot] = signal;
    }

    /// <summary>
    /// Connects an output signal on <paramref name="source"/> to an input signal on <paramref name="target"/> with an optional delivery delay in seconds.
    /// </summary>
    public void Connect(EntityId source, SignalId output, EntityId target, SignalId input, float delaySeconds = 0f)
    {
        _connections.Add(new Connection(source, output, target, input, System.Math.Max(0f, delaySeconds)));
    }

    /// <summary>
    /// Removes all connections and pending delayed signals involving the specified entity.
    /// </summary>
    public void DisconnectAll(EntityId entity)
    {
        for (int i = _connections.Count - 1; i >= 0; i--)
        {
            if (_connections[i].Source == entity || _connections[i].Target == entity)
            {
                _connections.RemoveAt(i);
            }
        }

        for (int i = _delayedCount - 1; i >= 0; i--)
        {
            if (_delayed[i].Signal.Target == entity || _delayed[i].Signal.Source == entity)
            {
                _delayed[i] = _delayed[--_delayedCount];
            }
        }
    }

    /// <summary>
    /// Routes and delivers all signals emitted during the previous frame plus any elapsed delayed signals.
    /// </summary>
    internal void Pump(EntityWorld world, float deltaTime)
    {
        _deliveredCount = 0;

        // 1. Advance delayed signals
        for (int i = _delayedCount - 1; i >= 0; i--)
        {
            _delayed[i].RemainingSeconds -= deltaTime;
            if (_delayed[i].RemainingSeconds <= 0f)
            {
                Signal ready = _delayed[i].Signal;
                _delayed[i] = _delayed[--_delayedCount];
                if (world.IsAlive(ready.Target))
                {
                    AppendDelivered(in ready);
                }
            }
        }

        // 2. Drain previous frame emissions
        int rawCount = Interlocked.Exchange(ref _pendingCount, 0);
        int count = System.Math.Min(rawCount, PendingCapacity);

        for (int i = 0; i < count; i++)
        {
            Signal s = _pending[i];
            if (s.Target.IsValid)
            {
                if (world.IsAlive(s.Target))
                {
                    AppendDelivered(in s);
                }
            }
            else
            {
                for (int c = 0; c < _connections.Count; c++)
                {
                    var conn = _connections[c];
                    if (conn.Source != s.Source || conn.Output != s.Id)
                    {
                        continue;
                    }

                    if (!world.IsAlive(conn.Target))
                    {
                        continue;
                    }

                    var routed = new Signal(s.Source, conn.Target, conn.Input, s.Value);
                    if (conn.DelaySeconds > 0f)
                    {
                        EnqueueDelayed(in routed, conn.DelaySeconds);
                    }
                    else
                    {
                        AppendDelivered(in routed);
                    }
                }
            }
        }

        // 3. Deliver to Actor scripts
        for (int i = 0; i < _deliveredCount; i++)
        {
            ref readonly Signal delivered = ref _delivered[i];
            if (world.TryGetActor(delivered.Target, out var actor))
            {
                actor.OnSignal(in delivered);
            }
        }
    }

    /// <summary>
    /// Clears all pending, delivered, delayed signals, connections, and overflow counters.
    /// </summary>
    internal void Clear()
    {
        Interlocked.Exchange(ref _pendingCount, 0);
        Interlocked.Exchange(ref _droppedCount, 0);
        _deliveredCount = 0;
        _delayedCount = 0;
        _connections.Clear();
    }

    private void AppendDelivered(in Signal signal)
    {
        if (_deliveredCount < DeliveredCapacity)
        {
            _delivered[_deliveredCount++] = signal;
        }
        else
        {
            Interlocked.Increment(ref _droppedCount);
        }
    }

    private void EnqueueDelayed(in Signal signal, float delaySeconds)
    {
        if (_delayedCount < DelayedCapacity)
        {
            _delayed[_delayedCount++] = new DelayedSignal { Signal = signal, RemainingSeconds = delaySeconds };
        }
        else
        {
            Interlocked.Increment(ref _droppedCount);
        }
    }

    private readonly struct Connection(EntityId source, SignalId output, EntityId target, SignalId input, float delaySeconds)
    {
        public readonly EntityId Source = source;
        public readonly SignalId Output = output;
        public readonly EntityId Target = target;
        public readonly SignalId Input = input;
        public readonly float DelaySeconds = delaySeconds;
    }

    private struct DelayedSignal
    {
        public Signal Signal;
        public float RemainingSeconds;
    }
}
