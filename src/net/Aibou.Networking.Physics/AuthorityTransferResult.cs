namespace Aibou.Networking.Physics;

/// <summary>
/// Encapsulates the outcome of an epoch-fenced <see cref="AuthorityTransferManager.RequestAuthority(NetEntityId, NetConnectionId, NetTick)"/> call.
/// </summary>
/// <param name="Decision">The server's grant or deny decision.</param>
/// <param name="EntityId">The replicated entity identifier targeted by the request.</param>
/// <param name="Owner">The authoritative owner connection (or <see cref="NetConnectionId.Invalid"/> when server-owned).</param>
/// <param name="Epoch">The current monotonically increasing authority fencing epoch for this entity.</param>
public readonly record struct AuthorityTransferResult(
    AuthorityTransferDecision Decision,
    NetEntityId EntityId,
    NetConnectionId Owner,
    uint Epoch)
{
    /// <summary>
    /// Gets a value indicating whether authority was granted to the requester.
    /// </summary>
    public bool IsGranted => Decision == AuthorityTransferDecision.Granted;
}
