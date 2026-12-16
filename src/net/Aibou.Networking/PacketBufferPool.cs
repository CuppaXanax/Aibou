namespace Aibou.Networking;

/// <summary>
/// Provides a fixed-capacity, preallocated slab of MTU-sized packet buffers with zero steady-state managed allocations.
/// </summary>
public sealed class PacketBufferPool : IDisposable
{
    /// <summary>
    /// The default MTU-sized buffer capacity in bytes (1,280 bytes, matching the IPv6 minimum MTU).
    /// </summary>
    public const int DefaultBufferSize = 1280;

    /// <summary>
    /// The recommended maximum payload size in bytes to avoid IP fragmentation and leave room for transport headers.
    /// </summary>
    public const int SafePayloadBudget = 1200;

    private readonly byte[] _slab;
    private readonly int[] _freeSlots;
    private readonly bool[] _inUse;
    private readonly uint[] _generations;
    private readonly object _gate = new();
    private int _freeCount;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PacketBufferPool"/> class.
    /// </summary>
    /// <param name="capacity">The total number of fixed-size packet buffer slots to preallocate.</param>
    /// <param name="bufferSize">The byte size of each packet buffer slot. Defaults to <see cref="DefaultBufferSize"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> or <paramref name="bufferSize"/> is less than or equal to zero.</exception>
    public PacketBufferPool(int capacity = 2048, int bufferSize = DefaultBufferSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferSize);

        Capacity = capacity;
        BufferSize = bufferSize;
        _slab = new byte[(long)capacity * bufferSize];
        _freeSlots = new int[capacity];
        _inUse = new bool[capacity];
        _generations = new uint[capacity];

        for (int i = 0; i < capacity; i++)
        {
            _freeSlots[i] = capacity - 1 - i;
            _generations[i] = 1u;
        }

        _freeCount = capacity;
    }

    /// <summary>
    /// Gets the total number of buffer slots managed by this pool.
    /// </summary>
    public int Capacity { get; }

    /// <summary>
    /// Gets the byte size of each buffer slot in this pool.
    /// </summary>
    public int BufferSize { get; }

    /// <summary>
    /// Gets the number of buffer slots currently available for rent.
    /// </summary>
    public int AvailableCount
    {
        get
        {
            lock (_gate)
            {
                return _freeCount;
            }
        }
    }

    /// <summary>
    /// Gets the number of buffer slots currently rented out.
    /// </summary>
    public int InUseCount
    {
        get
        {
            lock (_gate)
            {
                return Capacity - _freeCount;
            }
        }
    }

    /// <summary>
    /// Attempts to rent a packet buffer slot from the pool without allocating.
    /// </summary>
    /// <param name="buffer">When this method returns, contains the rented <see cref="PacketBuffer"/> if a slot was available; otherwise, an invalid handle.</param>
    /// <returns><see langword="true"/> if a slot was rented; otherwise, <see langword="false"/> when the pool is exhausted or disposed.</returns>
    public bool TryRent(out PacketBuffer buffer)
    {
        lock (_gate)
        {
            if (_disposed || _freeCount == 0)
            {
                buffer = default;
                return false;
            }

            int slot = _freeSlots[--_freeCount];
            _inUse[slot] = true;
            buffer = new PacketBuffer(this, slot, 0, _generations[slot]);
            return true;
        }
    }

    /// <summary>
    /// Rents a packet buffer slot from the pool, throwing if the pool is exhausted.
    /// </summary>
    /// <returns>A valid rented <see cref="PacketBuffer"/> handle.</returns>
    /// <exception cref="InvalidOperationException">No buffer slots are currently available.</exception>
    public PacketBuffer Rent()
    {
        if (!TryRent(out PacketBuffer buffer))
        {
            throw new InvalidOperationException("PacketBufferPool is exhausted.");
        }

        return buffer;
    }

    /// <summary>
    /// Returns a previously rented <see cref="PacketBuffer"/> slot back to this pool.
    /// Duplicate returns of an already-returned or reused slot are safely ignored.
    /// </summary>
    /// <param name="buffer">The packet buffer handle to return.</param>
    public void Return(PacketBuffer buffer)
    {
        int slot = buffer.SlotIndex;
        if ((uint)slot >= (uint)Capacity)
        {
            return;
        }

        lock (_gate)
        {
            if (!_inUse[slot] || _generations[slot] != buffer.Generation)
            {
                return;
            }

            _inUse[slot] = false;
            uint nextGen = unchecked(_generations[slot] + 1u);
            if (nextGen == 0u)
            {
                nextGen = 1u;
            }

            _generations[slot] = nextGen;
            _freeSlots[_freeCount++] = slot;
        }
    }

    internal Span<byte> GetSlotSpan(int slotIndex)
    {
        return _slab.AsSpan(slotIndex * BufferSize, BufferSize);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }
    }
}
