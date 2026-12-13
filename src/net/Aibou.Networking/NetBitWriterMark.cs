namespace Aibou.Networking;

/// <summary>
/// Captures a bookmark of a <see cref="NetBitWriter"/> stream position so callers can roll back partial writes that exceed a packet budget.
/// </summary>
public readonly struct NetBitWriterMark : IEquatable<NetBitWriterMark>
{
    internal NetBitWriterMark(int bitPosition, int byteIndex, ulong scratch, int scratchBits, bool overflowed)
    {
        BitPosition = bitPosition;
        ByteIndex = byteIndex;
        Scratch = scratch;
        ScratchBits = scratchBits;
        Overflowed = overflowed;
    }

    /// <summary>
    /// Gets the recorded bit offset from the start of the buffer.
    /// </summary>
    public int BitPosition { get; }

    internal int ByteIndex { get; }

    internal ulong Scratch { get; }

    internal int ScratchBits { get; }

    internal bool Overflowed { get; }

    /// <inheritdoc />
    public bool Equals(NetBitWriterMark other) =>
        BitPosition == other.BitPosition &&
        ByteIndex == other.ByteIndex &&
        Scratch == other.Scratch &&
        ScratchBits == other.ScratchBits &&
        Overflowed == other.Overflowed;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetBitWriterMark other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(BitPosition, ByteIndex, Scratch, ScratchBits, Overflowed);

    /// <summary>
    /// Determines whether two <see cref="NetBitWriterMark"/> values are equal.
    /// </summary>
    public static bool operator ==(NetBitWriterMark left, NetBitWriterMark right) => left.Equals(right);

    /// <summary>
    /// Determines whether two <see cref="NetBitWriterMark"/> values are not equal.
    /// </summary>
    public static bool operator !=(NetBitWriterMark left, NetBitWriterMark right) => !left.Equals(right);
}
