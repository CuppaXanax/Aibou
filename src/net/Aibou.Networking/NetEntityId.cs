using System.Globalization;

namespace Aibou.Networking;

/// <summary>
/// Represents a server-allocated 32-bit network entity identifier packing a 24-bit slot index and an 8-bit generation counter.
/// Wire packets always transmit <see cref="NetEntityId"/> rather than host-local entity identifiers.
/// </summary>
public readonly struct NetEntityId : IEquatable<NetEntityId>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetEntityId"/> struct.
    /// </summary>
    /// <param name="index">The 24-bit network entity slot index.</param>
    /// <param name="generation">The 8-bit non-zero generation counter.</param>
    public NetEntityId(int index, byte generation)
    {
        RawValue = ((uint)generation << 24) | ((uint)index & 0x00FF_FFFFu);
    }

    /// <summary>
    /// Gets the invalid network entity identifier (raw value 0).
    /// </summary>
    public static NetEntityId Invalid => default;

    /// <summary>
    /// Gets the packed 32-bit raw identifier value.
    /// </summary>
    public uint RawValue { get; }

    /// <summary>
    /// Returns <see langword="true"/> when <see cref="RawValue"/> is nonzero; it does not check whether the server currently recognizes this slot and generation.
    /// </summary>
    public bool IsValid => RawValue != 0;

    /// <summary>
    /// Gets the 24-bit slot index component.
    /// </summary>
    public int Index => (int)(RawValue & 0x00FF_FFFFu);

    /// <summary>
    /// Gets the 8-bit generation component.
    /// </summary>
    public byte Generation => (byte)(RawValue >> 24);

    /// <summary>
    /// Reconstructs a <see cref="NetEntityId"/> from its packed 32-bit raw value.
    /// </summary>
    public static NetEntityId FromRawValue(uint rawValue) =>
        new((int)(rawValue & 0x00FF_FFFFu), (byte)(rawValue >> 24));

    /// <inheritdoc />
    public bool Equals(NetEntityId other) => RawValue == other.RawValue;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetEntityId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (int)RawValue;

    /// <inheritdoc />
    public override string ToString() => IsValid
        ? string.Create(CultureInfo.InvariantCulture, $"NetEntityId({Index}:g{Generation})")
        : "NetEntityId(Invalid)";

    /// <summary>Determines whether two <see cref="NetEntityId"/> values are equal.</summary>
    public static bool operator ==(NetEntityId left, NetEntityId right) => left.RawValue == right.RawValue;

    /// <summary>Determines whether two <see cref="NetEntityId"/> values are not equal.</summary>
    public static bool operator !=(NetEntityId left, NetEntityId right) => left.RawValue != right.RawValue;
}
