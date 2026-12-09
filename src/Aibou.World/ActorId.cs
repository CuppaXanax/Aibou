using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Core.Math;

namespace Aibou.World;

/// <summary>
/// Generational 32-bit Actor handle (24-bit slot index + 8-bit generation).
/// </summary>
public readonly struct ActorId : IEquatable<ActorId>
{
    public readonly uint RawValue;
    public static ActorId Invalid => default;
    public bool IsValid => RawValue != 0;
    public int SlotIndex => (int)(RawValue & 0x00FF_FFFFu);
    public byte Generation => (byte)(RawValue >> 24);

    public ActorId(int slotIndex, byte generation)
    {
        RawValue = ((uint)generation << 24) | ((uint)slotIndex & 0x00FF_FFFFu);
    }

    public bool Equals(ActorId other) => RawValue == other.RawValue;
    public override bool Equals(object? obj) => obj is ActorId other && Equals(other);
    public override int GetHashCode() => (int)RawValue;
    public static bool operator ==(ActorId a, ActorId b) => a.RawValue == b.RawValue;
    public static bool operator !=(ActorId a, ActorId b) => a.RawValue != b.RawValue;
    public override string ToString() => IsValid ? $"ActorId({SlotIndex}:g{Generation})" : "ActorId(Invalid)";
}
