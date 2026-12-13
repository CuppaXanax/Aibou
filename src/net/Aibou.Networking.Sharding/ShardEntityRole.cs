namespace Aibou.Networking.Sharding;

/// <summary>
/// Role of a replicated entity on a specific <see cref="ShardNode"/>.
/// </summary>
public enum ShardEntityRole : byte
{
    /// <summary>Entity is not tracked by this shard.</summary>
    None = 0,

    /// <summary>This shard is the sole authoritative owner of the entity.</summary>
    Authoritative = 1,

    /// <summary>This shard is actively executing a 3-phase fenced handoff to a target shard.</summary>
    TransferringOut = 2,

    /// <summary>This shard holds a read-only S2S border-band proxy replicated from the authoritative shard.</summary>
    BorderProxy = 3,
}
