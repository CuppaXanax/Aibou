using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Memory;

/// <summary>
/// Generational 32-bit handle: 24-bit slot index (16M slots) + 8-bit generation tag.
/// </summary>
public readonly struct Handle<T> : IEquatable<Handle<T>>
{
    public readonly uint RawValue;

    public static Handle<T> Invalid => default;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Handle(uint index, byte generation)
    {
        RawValue = ((uint)generation << 24) | (index & 0x00FF_FFFFu);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Handle(uint rawValue) => RawValue = rawValue;

    public bool IsValid => RawValue != 0;
    public uint Index => RawValue & 0x00FF_FFFFu;
    public byte Generation => (byte)(RawValue >> 24);

    public bool Equals(Handle<T> other) => RawValue == other.RawValue;
    public override bool Equals(object? obj) => obj is Handle<T> other && Equals(other);
    public override int GetHashCode() => (int)RawValue;
    public static bool operator ==(Handle<T> a, Handle<T> b) => a.RawValue == b.RawValue;
    public static bool operator !=(Handle<T> a, Handle<T> b) => a.RawValue != b.RawValue;
    public override string ToString() => IsValid ? $"Handle<{typeof(T).Name}>({Index}:g{Generation})" : $"Handle<{typeof(T).Name}>(Invalid)";
}
