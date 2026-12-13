namespace Aibou.Networking.Sharding;

/// <summary>
/// Monotonic-epoch authority lease for a replicated entity in <see cref="ShardDirectory"/>.
/// </summary>
/// <param name="OwnerShard">The sole authoritative shard owning this entity for <see cref="Epoch"/>.</param>
/// <param name="Epoch">The strictly monotonic fencing epoch.</param>
public readonly record struct ShardEntityLease(ShardId OwnerShard, uint Epoch)
{
    /// <summary>Gets a value indicating whether this lease references a valid shard and non-zero epoch.</summary>
    public bool IsValid => OwnerShard.IsValid && Epoch != 0;
}
