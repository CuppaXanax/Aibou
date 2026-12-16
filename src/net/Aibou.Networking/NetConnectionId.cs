using System.Globalization;

namespace Aibou.Networking;

/// <summary>
/// Identifies a logical network connection managed by an <see cref="INetTransport"/>.
/// A value of zero represents <see cref="Invalid"/>.
/// </summary>
public readonly struct NetConnectionId : IEquatable<NetConnectionId>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetConnectionId"/> struct.
    /// </summary>
    /// <param name="value">The raw connection identifier. Zero indicates an invalid connection.</param>
    public NetConnectionId(uint value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets the invalid connection identifier (value 0).
    /// </summary>
    public static NetConnectionId Invalid => default;

    /// <summary>
    /// Gets the raw 32-bit connection identifier value.
    /// </summary>
    public uint Value { get; }

    /// <summary>
    /// Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the transport currently has that connection open.
    /// </summary>
    public bool IsValid => Value != 0;

    /// <inheritdoc />
    public bool Equals(NetConnectionId other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetConnectionId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (int)Value;

    /// <inheritdoc />
    public override string ToString() => IsValid
        ? string.Create(CultureInfo.InvariantCulture, $"NetConnectionId({Value})")
        : "NetConnectionId(Invalid)";

    /// <summary>
    /// Determines whether two <see cref="NetConnectionId"/> values are equal.
    /// </summary>
    public static bool operator ==(NetConnectionId left, NetConnectionId right) => left.Value == right.Value;

    /// <summary>
    /// Determines whether two <see cref="NetConnectionId"/> values are not equal.
    /// </summary>
    public static bool operator !=(NetConnectionId left, NetConnectionId right) => left.Value != right.Value;
}
