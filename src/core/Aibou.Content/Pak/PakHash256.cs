using System.Buffers.Binary;

namespace Aibou.Content.Pak;

/// <summary>Stores a SHA-256 digest inline without per-entry byte-array or string allocations.</summary>
public readonly struct PakHash256 : IEquatable<PakHash256>
{
    private readonly ulong _part0;
    private readonly ulong _part1;
    private readonly ulong _part2;
    private readonly ulong _part3;

    /// <summary>Creates a digest from exactly 32 bytes.</summary>
    public PakHash256(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 32)
        {
            throw new ArgumentException("A SHA-256 digest must contain 32 bytes.", nameof(bytes));
        }

        _part0 = BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        _part1 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
        _part2 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[16..]);
        _part3 = BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]);
    }

    /// <summary>Copies the digest bytes into caller-owned memory.</summary>
    public void CopyTo(Span<byte> destination)
    {
        if (destination.Length < 32)
        {
            throw new ArgumentException("Destination must contain at least 32 bytes.", nameof(destination));
        }

        BinaryPrimitives.WriteUInt64LittleEndian(destination, _part0);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], _part1);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[16..], _part2);
        BinaryPrimitives.WriteUInt64LittleEndian(destination[24..], _part3);
    }

    /// <summary>Formats the digest as uppercase hexadecimal for manifests and diagnostics.</summary>
    public string ToHexString()
    {
        Span<byte> bytes = stackalloc byte[32];
        CopyTo(bytes);
        return Convert.ToHexString(bytes);
    }

    /// <inheritdoc />
    public override string ToString() => ToHexString();

    /// <inheritdoc />
    public bool Equals(PakHash256 other) =>
        _part0 == other._part0 && _part1 == other._part1 &&
        _part2 == other._part2 && _part3 == other._part3;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PakHash256 other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(_part0, _part1, _part2, _part3);

    /// <summary>Determines whether two digests are equal.</summary>
    public static bool operator ==(PakHash256 left, PakHash256 right) => left.Equals(right);

    /// <summary>Determines whether two digests differ.</summary>
    public static bool operator !=(PakHash256 left, PakHash256 right) => !left.Equals(right);
}
