using System.Runtime.CompilerServices;

namespace Aibou.Core.Memory;

/// <summary>
/// Bounded, fixed-capacity ring buffer with zero steady-state allocations.
/// Thread-safe via lightweight spin/lock discipline for producer-consumer queues.
/// </summary>
public sealed class FixedRingQueue<T>
{
    private readonly T[] _buffer;
    private readonly int _mask;
    private int _head;
    private int _tail;
    private int _count;
    private readonly object _gate = new();

    /// <summary>Initializes a new instance of <see cref="FixedRingQueue{T}"/>.</summary>
    public FixedRingQueue(int capacityPowerOfTwo)
    {
        if (capacityPowerOfTwo <= 0 || (capacityPowerOfTwo & (capacityPowerOfTwo - 1)) != 0)
        {
            throw new ArgumentException("Capacity must be a positive power of two.", nameof(capacityPowerOfTwo));
        }

        _buffer = new T[capacityPowerOfTwo];
        _mask = capacityPowerOfTwo - 1;
    }

    /// <summary>Gets the capacity.</summary>
    public int Capacity => _buffer.Length;
    /// <summary>The count.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    /// <summary>Returns false without modifying the queue when all slots are occupied.</summary>
    [Diagnostics.MustUseReturnValue]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryEnqueue(in T item)
    {
        lock (_gate)
        {
            if (_count == _buffer.Length)
            {
                return false;
            }

            _buffer[_tail] = item;
            _tail = (_tail + 1) & _mask;
            _count++;
            return true;
        }
    }

    /// <summary>Attempts to dequeue.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryDequeue(out T item)
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                item = default!;
                return false;
            }

            item = _buffer[_head];
            _buffer[_head] = default!;
            _head = (_head + 1) & _mask;
            _count--;
            return true;
        }
    }

    /// <summary>Clears all entries.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_buffer, 0, _buffer.Length);
            _head = 0;
            _tail = 0;
            _count = 0;
        }
    }
}
