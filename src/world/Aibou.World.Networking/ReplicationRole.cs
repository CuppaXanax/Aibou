namespace Aibou.World.Networking;

/// <summary>
/// Specifies whether a <see cref="ReplicationManager"/> and <see cref="NetTickDriver"/> operate as an authoritative server or a replicating client.
/// </summary>
public enum ReplicationRole : byte
{
    /// <summary>
    /// Authoritative server that polls ECS tables, tracks per-connection baselines, and emits delta snapshots.
    /// </summary>
    Server = 0,

    /// <summary>
    /// Replicating client that decodes incoming snapshots into its local <see cref="Aibou.World.EntityWorld"/> and sends acknowledgments.
    /// </summary>
    Client = 1
}
