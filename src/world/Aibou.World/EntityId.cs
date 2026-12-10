namespace Aibou.World;

/// <summary>
/// Represents a 32-bit generational entity identifier packing a 24-bit slot index and an 8-bit generation counter.
/// This value type is blittable and safe to pass across native ABI boundaries.
/// </summary>
public readonly struct EntityId : IEquatable<EntityId>
{
    public readonly uint RawValue;

    public static EntityId Invalid => default;
    public bool IsValid => RawValue != 0;
    public int SlotIndex => (int)(RawValue & 0x00FF_FFFFu);
    public byte Generation => (byte)(RawValue >> 24);

    public EntityId(int slotIndex, byte generation)
    {
        RawValue = ((uint)generation << 24) | ((uint)slotIndex & 0x00FF_FFFFu);
    }

    public static EntityId FromRawValue(uint rawValue) =>
        new((int)(rawValue & 0x00FF_FFFFu), (byte)(rawValue >> 24));

    public bool Equals(EntityId other) => RawValue == other.RawValue;
    public override bool Equals(object? obj) => obj is EntityId other && Equals(other);
    public override int GetHashCode() => (int)RawValue;
    public static bool operator ==(EntityId a, EntityId b) => a.RawValue == b.RawValue;
    public static bool operator !=(EntityId a, EntityId b) => a.RawValue != b.RawValue;
    public override string ToString() => IsValid ? $"EntityId({SlotIndex}:g{Generation})" : "EntityId(Invalid)";
}
