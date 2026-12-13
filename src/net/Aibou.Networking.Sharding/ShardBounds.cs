namespace Aibou.Networking.Sharding;

/// <summary>
/// Defines a 2D XZ spatial partition owned by a shard together with a border band width greater than or equal to the maximum interaction radius.
/// </summary>
public readonly record struct ShardBounds
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShardBounds"/> struct.
    /// </summary>
    /// <param name="shardId">The owning shard identifier.</param>
    /// <param name="minX">Inclusive minimum X boundary.</param>
    /// <param name="maxX">Exclusive maximum X boundary.</param>
    /// <param name="minZ">Inclusive minimum Z boundary.</param>
    /// <param name="maxZ">Exclusive maximum Z boundary.</param>
    /// <param name="borderBandWidth">Border band width (must be non-negative and at least the interaction radius).</param>
    public ShardBounds(ShardId shardId, float minX, float maxX, float minZ, float maxZ, float borderBandWidth)
    {
        if (!shardId.IsValid)
        {
            throw new ArgumentException("ShardId must be valid.", nameof(shardId));
        }

        if (maxX <= minX)
        {
            throw new ArgumentOutOfRangeException(nameof(maxX), "MaxX must be greater than MinX.");
        }

        if (maxZ <= minZ)
        {
            throw new ArgumentOutOfRangeException(nameof(maxZ), "MaxZ must be greater than MinZ.");
        }

        if (borderBandWidth < 0f || !float.IsFinite(borderBandWidth))
        {
            throw new ArgumentOutOfRangeException(nameof(borderBandWidth), "BorderBandWidth must be finite and non-negative.");
        }

        ShardId = shardId;
        MinX = minX;
        MaxX = maxX;
        MinZ = minZ;
        MaxZ = maxZ;
        BorderBandWidth = borderBandWidth;
    }

    /// <summary>Gets the shard identifier owning this spatial partition.</summary>
    public ShardId ShardId { get; }

    /// <summary>Gets the inclusive minimum X coordinate.</summary>
    public float MinX { get; }

    /// <summary>Gets the exclusive maximum X coordinate.</summary>
    public float MaxX { get; }

    /// <summary>Gets the inclusive minimum Z coordinate.</summary>
    public float MinZ { get; }

    /// <summary>Gets the exclusive maximum Z coordinate.</summary>
    public float MaxZ { get; }

    /// <summary>Gets the border band width used for S2S proxy replication and seamless handoffs.</summary>
    public float BorderBandWidth { get; }

    /// <summary>
    /// Returns <see langword="true"/> if (<paramref name="x"/>, <paramref name="z"/>) lies inside this shard's primary authoritative bounds.
    /// </summary>
    public bool Contains(float x, float z) =>
        x >= MinX && x < MaxX && z >= MinZ && z < MaxZ;

    /// <summary>
    /// Returns <see langword="true"/> if (<paramref name="x"/>, <paramref name="z"/>) lies inside this shard's primary bounds or its surrounding border band.
    /// </summary>
    public bool IntersectsExtended(float x, float z) =>
        x >= MinX - BorderBandWidth &&
        x <= MaxX + BorderBandWidth &&
        z >= MinZ - BorderBandWidth &&
        z <= MaxZ + BorderBandWidth;

    /// <summary>
    /// Returns <see langword="true"/> if (<paramref name="x"/>, <paramref name="z"/>) lies inside the primary bounds and within <see cref="BorderBandWidth"/> of any partition edge.
    /// </summary>
    public bool IsNearBorder(float x, float z)
    {
        if (!Contains(x, z))
        {
            return false;
        }

        return (x - MinX) <= BorderBandWidth ||
               (MaxX - x) <= BorderBandWidth ||
               (z - MinZ) <= BorderBandWidth ||
               (MaxZ - z) <= BorderBandWidth;
    }
}
