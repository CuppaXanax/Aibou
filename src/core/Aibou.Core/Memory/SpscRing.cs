using System.Runtime.CompilerServices;
using System.Threading;

namespace Aibou.Core.Memory;

/// <summary>
/// Provides a wait-free, single-producer single-consumer bounded ring buffer with power-of-two capacity and zero steady-state allocations.
/// </summary>
/// <typeparam name="T">The element type stored in the ring buffer.</typeparam>
public sealed class SpscRing<T>
{
    private readonly T[] _buffer;
    private readonly int _mask;

    // Non-generic explicit-layout PaddedLong structs guarantee cache-line separation that CLR auto-layout cannot collapse.
    private PaddedLong _head;
    private PaddedLong _tail;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpscRing{T}"/> class with the specified power-of-two capacity.
    /// </summary>
    /// <param name="capacityPowerOfTwo">The ring buffer capacity. Must be a power of two greater than or equal to 2.</param>
    /// <exception cref="ArgumentException"><paramref name="capacityPowerOfTwo"/> is less than 2 or not a power of two.</exception>
    public SpscRing(int capacityPowerOfTwo)
    {
        if (capacityPowerOfTwo < 2 || (capacityPowerOfTwo & (capacityPowerOfTwo - 1)) != 0)
        {
            throw new ArgumentException("Capacity must be a power of two greater than or equal to 2.", nameof(capacityPowerOfTwo));
        }

        _buffer = new T[capacityPowerOfTwo];
        _mask = capacityPowerOfTwo - 1;
    }

    /// <summary>
    /// Gets the maximum number of items the ring buffer can hold simultaneously.
    /// </summary>
    public int Capacity => _buffer.Length;

    /// <summary>
    /// Gets the approximate number of items currently stored in the ring buffer.
    /// </summary>
    public int Count
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            long tail = Volatile.Read(ref _tail.Value);
            long head = Volatile.Read(ref _head.Value);
            return (int)(tail - head);
        }
    }

    /// <summary>
    /// Gets a value indicating whether the ring buffer currently contains no items.
    /// </summary>
    public bool IsEmpty
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Volatile.Read(ref _tail.Value) == Volatile.Read(ref _head.Value);
    }

    /// <summary>
    /// Attempts to enqueue an item from the single producer thread without blocking or allocating.
    /// </summary>
    /// <param name="item">The item to enqueue.</param>
    /// <returns><see langword="true"/> if the item was enqueued; otherwise, <see langword="false"/> if the ring is full.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryEnqueue(in T item)
    {
        long tail = _tail.Value;
        long head = Volatile.Read(ref _head.Value);
        if (tail - head >= _buffer.Length)
        {
            return false;
        }

        _buffer[(int)(tail & _mask)] = item;
        Volatile.Write(ref _tail.Value, tail + 1);
        return true;
    }

    /// <summary>
    /// Attempts to dequeue an item from the single consumer thread without blocking or allocating.
    /// </summary>
    /// <param name="item">When this method returns, contains the dequeued item if available; otherwise, the default value of <typeparamref name="T"/>.</param>
    /// <returns><see langword="true"/> if an item was dequeued; otherwise, <see langword="false"/> if the ring is empty.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryDequeue(out T item)
    {
        long head = _head.Value;
        long tail = Volatile.Read(ref _tail.Value);
        if (head == tail)
        {
            item = default!;
            return false;
        }

        int slot = (int)(head & _mask);
        item = _buffer[slot];
        if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
        {
            _buffer[slot] = default!;
        }

        Volatile.Write(ref _head.Value, head + 1);
        return true;
    }

    /// <summary>
    /// Clears all buffered items and resets the producer and consumer indices. Call only when neither producer nor consumer is active.
    /// </summary>
    public void Clear()
    {
        Array.Clear(_buffer, 0, _buffer.Length);
        Volatile.Write(ref _head.Value, 0);
        Volatile.Write(ref _tail.Value, 0);
    }
}
