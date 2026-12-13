using System.Globalization;

namespace Aibou.Networking;

/// <summary>
/// Represents an authoritative, wrapping 32-bit network simulation tick with RFC 1982 serial-number comparison semantics.
/// </summary>
public readonly struct NetTick : IEquatable<NetTick>, IComparable<NetTick>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetTick"/> struct.
    /// </summary>
    /// <param name="value">The raw 32-bit tick counter value.</param>
    public NetTick(uint value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets the raw 32-bit unsigned tick value.
    /// </summary>
    public uint Value { get; }

    /// <summary>
    /// Determines whether this tick is strictly newer than <paramref name="other"/> using wrapping serial-number arithmetic.
    /// </summary>
    public bool IsNewerThan(NetTick other) => unchecked((int)(Value - other.Value)) > 0;

    /// <summary>
    /// Returns the signed tick difference <c>this - other</c> using wrapping serial-number arithmetic.
    /// </summary>
    public int Difference(NetTick other) => unchecked((int)(Value - other.Value));

    /// <summary>
    /// Returns a new <see cref="NetTick"/> advanced by <paramref name="delta"/> ticks.
    /// </summary>
    public NetTick Add(uint delta) => new(unchecked(Value + delta));

    /// <inheritdoc />
    public bool Equals(NetTick other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is NetTick other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => (int)Value;

    /// <inheritdoc />
    public int CompareTo(NetTick other) => Difference(other);

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"NetTick({Value})");

    /// <summary>Determines whether two <see cref="NetTick"/> values are equal.</summary>
    public static bool operator ==(NetTick left, NetTick right) => left.Value == right.Value;

    /// <summary>Determines whether two <see cref="NetTick"/> values are not equal.</summary>
    public static bool operator !=(NetTick left, NetTick right) => left.Value != right.Value;

    /// <summary>Determines whether <paramref name="left"/> is strictly newer than <paramref name="right"/>.</summary>
    public static bool operator >(NetTick left, NetTick right) => left.IsNewerThan(right);

    /// <summary>Determines whether <paramref name="left"/> is strictly older than <paramref name="right"/>.</summary>
    public static bool operator <(NetTick left, NetTick right) => right.IsNewerThan(left);

    /// <summary>Determines whether <paramref name="left"/> is newer than or equal to <paramref name="right"/>.</summary>
    public static bool operator >=(NetTick left, NetTick right) => left.Difference(right) >= 0;

    /// <summary>Determines whether <paramref name="left"/> is older than or equal to <paramref name="right"/>.</summary>
    public static bool operator <=(NetTick left, NetTick right) => left.Difference(right) <= 0;

    /// <summary>Advances a <see cref="NetTick"/> by <paramref name="delta"/>.</summary>
    public static NetTick operator +(NetTick tick, uint delta) => tick.Add(delta);

    /// <summary>Increments a <see cref="NetTick"/> by one.</summary>
    public static NetTick operator ++(NetTick tick) => tick.Add(1u);
}
