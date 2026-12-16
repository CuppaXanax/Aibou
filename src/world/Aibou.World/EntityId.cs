namespace Aibou.World;

/// <summary>
/// Represents a 32-bit generational entity identifier packing a 24-bit slot index and an 8-bit generation counter.
/// This value type is blittable and safe to pass across native ABI boundaries.
/// </summary>
public readonly struct EntityId : IEquatable<EntityId>
{
    /// <summary>The raw value.</summary>
    public readonly uint RawValue;

    /// <summary>Gets the sentinel identifier that does not refer to an entity.</summary>
    public static EntityId Invalid => default;
    /// <summary>Returns <see langword="true"/> when <see cref="RawValue"/> is nonzero; use <see cref="EntityWorld.IsAlive"/> to check whether the slot and generation are currently live.</summary>
    public bool IsValid => RawValue != 0;
    /// <summary>Gets the entity's registry slot index.</summary>
    public int SlotIndex => (int)(RawValue & 0x00FF_FFFFu);
    /// <summary>Gets the slot generation used to reject identifiers from earlier allocations.</summary>
    public byte Generation => (byte)(RawValue >> 24);

    /// <summary>Initializes a new instance of <see cref="EntityId"/>.</summary>
    public EntityId(int slotIndex, byte generation)
    {
        RawValue = ((uint)generation << 24) | ((uint)slotIndex & 0x00FF_FFFFu);
    }

    /// <summary>Creates an instance from raw value.</summary>
    public static EntityId FromRawValue(uint rawValue) =>
        new((int)(rawValue & 0x00FF_FFFFu), (byte)(rawValue >> 24));

    /// <summary>Determines whether the specified value is equal to this instance.</summary>
    public bool Equals(EntityId other) => RawValue == other.RawValue;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is EntityId other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => (int)RawValue;
    /// <summary>Determines whether two instances are equal.</summary>
    public static bool operator ==(EntityId a, EntityId b) => a.RawValue == b.RawValue;
    /// <summary>Determines whether two instances are not equal.</summary>
    public static bool operator !=(EntityId a, EntityId b) => a.RawValue != b.RawValue;
    /// <inheritdoc />
    public override string ToString() => IsValid ? $"EntityId({SlotIndex}:g{Generation})" : "EntityId(Invalid)";
}
