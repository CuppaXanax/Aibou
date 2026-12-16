using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Memory;

/// <summary>
/// Generational 32-bit handle: 24-bit slot index (16M slots) + 8-bit generation tag.
/// </summary>
public readonly struct Handle<T> : IEquatable<Handle<T>>
{
    /// <summary>The raw value.</summary>
    public readonly uint RawValue;

    /// <summary>Gets the sentinel value that does not identify a resource.</summary>
    public static Handle<T> Invalid => default;

    /// <summary>Initializes a new instance of <see cref="Handle{T}"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Handle(uint index, byte generation)
    {
        RawValue = ((uint)generation << 24) | (index & 0x00FF_FFFFu);
    }

    /// <summary>Initializes a new instance of <see cref="Handle{T}"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Handle(uint rawValue) => RawValue = rawValue;

    /// <summary>Returns <see langword="true"/> when <see cref="RawValue"/> is nonzero; it does not check the pool's current slot generation or allocation state.</summary>
    public bool IsValid => RawValue != 0;
    /// <summary>Gets the index of the allocated slot in its unmanaged pool.</summary>
    public uint Index => RawValue & 0x00FF_FFFFu;
    /// <summary>Gets the slot generation used to reject stale handles.</summary>
    public byte Generation => (byte)(RawValue >> 24);

    /// <summary>Determines whether the specified value is equal to this instance.</summary>
    public bool Equals(Handle<T> other) => RawValue == other.RawValue;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Handle<T> other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => (int)RawValue;
    /// <summary>Determines whether two instances are equal.</summary>
    public static bool operator ==(Handle<T> a, Handle<T> b) => a.RawValue == b.RawValue;
    /// <summary>Determines whether two instances are not equal.</summary>
    public static bool operator !=(Handle<T> a, Handle<T> b) => a.RawValue != b.RawValue;
    /// <inheritdoc />
    public override string ToString() => IsValid ? $"Handle<{typeof(T).Name}>({Index}:g{Generation})" : $"Handle<{typeof(T).Name}>(Invalid)";
}
