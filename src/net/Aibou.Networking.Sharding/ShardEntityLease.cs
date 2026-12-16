namespace Aibou.Networking.Sharding;

/// <summary>
/// Monotonic-epoch authority lease for a replicated entity in <see cref="ShardDirectory"/>.
/// </summary>
/// <param name="OwnerShard">The sole authoritative shard owning this entity for <see cref="Epoch"/>.</param>
/// <param name="Epoch">The strictly monotonic fencing epoch.</param>
public readonly record struct ShardEntityLease(ShardId OwnerShard, uint Epoch)
{
    /// <summary>Returns <see langword="true"/> when the shard ID is nonzero and the epoch is nonzero; it does not verify current authority in a directory.</summary>
    public bool IsValid => OwnerShard.IsValid && Epoch != 0;
}
