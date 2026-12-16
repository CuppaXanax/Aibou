namespace Aibou.Networking;

/// <summary>
/// Represents a rented packet buffer slice backed by a <see cref="PacketBufferPool"/> slab.
/// Call <see cref="Release"/> once processing is complete to return the slot to its owning pool without managed allocations.
/// </summary>
public readonly struct PacketBuffer : IEquatable<PacketBuffer>
{
    private readonly PacketBufferPool? _pool;
    private readonly uint _generation;

    /// <summary>
    /// Initializes a new instance of the <see cref="PacketBuffer"/> struct.
    /// </summary>
    /// <param name="pool">The owning packet buffer pool.</param>
    /// <param name="slotIndex">The zero-based slab slot index within <paramref name="pool"/>.</param>
    /// <param name="length">The number of valid payload bytes currently written in the buffer.</param>
    /// <param name="generation">The owning slot generation counter for stale-release detection.</param>
    internal PacketBuffer(PacketBufferPool pool, int slotIndex, int length, uint generation)
    {
        _pool = pool;
        SlotIndex = slotIndex;
        Length = length;
        _generation = generation;
    }

    internal uint Generation => _generation;

    /// <summary>
    /// Gets the zero-based slab slot index within the owning <see cref="PacketBufferPool"/>.
    /// </summary>
    public int SlotIndex { get; }

    /// <summary>
    /// Gets the number of valid payload bytes in this packet buffer.
    /// </summary>
    public int Length { get; }

    /// <summary>
    /// Gets the maximum byte capacity of this packet buffer slot.
    /// </summary>
    public int Capacity => _pool is not null ? _pool.BufferSize : 0;

    /// <summary>
    /// Returns <see langword="true"/> when the handle has an owning pool and a non-negative slot index; it does not verify that the slot is still rented at this generation.
    /// </summary>
    public bool IsValid => _pool is not null && SlotIndex >= 0;

    /// <summary>
    /// Gets a writable <see cref="Span{T}"/> covering the full capacity of this packet buffer slot.
    /// </summary>
    public Span<byte> BufferSpan => _pool is not null ? _pool.GetSlotSpan(SlotIndex) : Span<byte>.Empty;

    /// <summary>
    /// Gets a read-only <see cref="ReadOnlySpan{T}"/> covering the active <see cref="Length"/> payload bytes.
    /// </summary>
    public ReadOnlySpan<byte> Payload => _pool is not null ? _pool.GetSlotSpan(SlotIndex).Slice(0, Length) : ReadOnlySpan<byte>.Empty;

    /// <summary>
    /// Returns a new <see cref="PacketBuffer"/> handle referencing the same slab slot with the specified active payload length.
    /// </summary>
    /// <param name="length">The active payload length in bytes, from 0 to <see cref="Capacity"/>.</param>
    /// <returns>A <see cref="PacketBuffer"/> handle with the updated payload length.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="length"/> is negative or exceeds <see cref="Capacity"/>.</exception>
    public PacketBuffer WithLength(int length)
    {
        if (_pool is null)
        {
            throw new InvalidOperationException("Cannot set length on an invalid PacketBuffer.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, _pool.BufferSize);
        return new PacketBuffer(_pool, SlotIndex, length, _generation);
    }

    /// <summary>
    /// Returns this packet buffer slot to its owning <see cref="PacketBufferPool"/>.
    /// Calling this method on an invalid handle is a no-op.
    /// </summary>
    public void Release()
    {
        _pool?.Return(this);
    }

    /// <inheritdoc />
    public bool Equals(PacketBuffer other) =>
        ReferenceEquals(_pool, other._pool) &&
        SlotIndex == other.SlotIndex &&
        Length == other.Length &&
        _generation == other._generation;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PacketBuffer other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_pool, SlotIndex, Length, _generation);

    /// <summary>
    /// Determines whether two <see cref="PacketBuffer"/> handles are equal.
    /// </summary>
    public static bool operator ==(PacketBuffer left, PacketBuffer right) => left.Equals(right);

    /// <summary>
    /// Determines whether two <see cref="PacketBuffer"/> handles are not equal.
    /// </summary>
    public static bool operator !=(PacketBuffer left, PacketBuffer right) => !left.Equals(right);
}
