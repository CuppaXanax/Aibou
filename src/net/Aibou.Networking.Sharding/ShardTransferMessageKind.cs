namespace Aibou.Networking.Sharding;

/// <summary>
/// Wire message kinds for server-to-server shard handoffs and border-band proxy replication.
/// </summary>
public enum ShardTransferMessageKind : byte
{
    /// <summary>Unspecified or invalid message kind.</summary>
    None = 0,

    /// <summary>Phase 1: Source shard proposes fenced authority transfer to target shard at epoch + 1.</summary>
    Prepare = 1,

    /// <summary>Phase 2: Target shard has atomically fenced epoch + 1 in the directory and accepted authority.</summary>
    Accept = 2,

    /// <summary>Phase 3: Source shard confirms it has demoted its local copy to a border proxy.</summary>
    Commit = 3,

    /// <summary>Timeout abort: Source shard fenced epoch + 1 for itself and retains authority.</summary>
    Abort = 4,

    /// <summary>Border-band proxy state synchronization from authoritative shard to neighboring shard.</summary>
    ProxySync = 5,

    /// <summary>Border-band proxy removal notification when an entity leaves the neighbor's border band.</summary>
    ProxyRemove = 6,
}
