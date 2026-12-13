namespace Aibou.Networking;

/// <summary>
/// Defines casual co-op host-migration hooks for periodically serializing server-only snapshot blobs to a backup peer and promoting a deterministically elected backup host on disconnect.
/// </summary>
public interface IHostMigrationProvider
{
    /// <summary>
    /// Gets a value indicating whether this peer currently holds a valid migration snapshot and can promote itself to host.
    /// </summary>
    bool CanPromoteToHost { get; }

    /// <summary>
    /// Serializes authoritative host-only session state into <paramref name="destination"/> and returns the number of bytes written.
    /// </summary>
    int WriteMigrationSnapshot(Span<byte> destination);

    /// <summary>
    /// Restores authoritative host-only session state from a previously streamed migration snapshot blob.
    /// </summary>
    bool TryRestoreMigrationSnapshot(ReadOnlySpan<byte> snapshot);

    /// <summary>
    /// Deterministically selects the next backup host peer identifier from <paramref name="activePeerIds"/>.
    /// </summary>
    string SelectBackupHost(ReadOnlySpan<string> activePeerIds);
}
