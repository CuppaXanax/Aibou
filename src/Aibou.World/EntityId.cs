namespace Aibou.World;

/// <summary>
/// Universal generational 32-bit Entity handle (24-bit slot index up to 16.7M entities + 8-bit generation).
/// Blittable and zero-allocation; crosses the Native AOT ABI directly.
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

    public bool Equals(EntityId other) => RawValue == other.RawValue;
    public override bool Equals(object? obj) => obj is EntityId other && Equals(other);
    public override int GetHashCode() => (int)RawValue;
    public static bool operator ==(EntityId a, EntityId b) => a.RawValue == b.RawValue;
    public static bool operator !=(EntityId a, EntityId b) => a.RawValue != b.RawValue;
    public override string ToString() => IsValid ? $"EntityId({SlotIndex}:g{Generation})" : "EntityId(Invalid)";
}
