namespace Aibou.Networking.Sharding;

/// <summary>
/// Soft-state client session record persisted in <see cref="ShardDirectory"/> so a backup <see cref="ShardGateway"/> can resume a client after gateway failover.
/// </summary>
/// <param name="SessionToken">Unique session token presented by the client on connect or reconnect.</param>
/// <param name="PlayerEntityId">The client's stable <see cref="NetEntityId"/> across shard handoffs and gateway failover.</param>
/// <param name="PrimaryShard">The shard currently authoritative for <see cref="PlayerEntityId"/>.</param>
/// <param name="ViewRadius">The client's spatial view radius in world units.</param>
public readonly record struct ShardClientSession(
    ulong SessionToken,
    NetEntityId PlayerEntityId,
    ShardId PrimaryShard,
    float ViewRadius);
