namespace Aibou.Networking;

/// <summary>Outcome of a listen-server host promotion and peer reconnect attempt.</summary>
public readonly struct HostMigrationResult
{
    /// <summary>Initializes a migration outcome.</summary>
    public HostMigrationResult(bool succeeded, string? newHostPeerId, TimeSpan snapshotAge, string? failureReason)
    {
        Succeeded = succeeded;
        NewHostPeerId = newHostPeerId;
        SnapshotAge = snapshotAge;
        FailureReason = failureReason;
    }

    /// <summary>Gets whether snapshot restore, re-signaling, and reconnect completed.</summary>
    public bool Succeeded { get; }

    /// <summary>Gets the elected backup peer, if promotion succeeded.</summary>
    public string? NewHostPeerId { get; }

    /// <summary>Gets the age of the last server-only snapshot at promotion time.</summary>
    public TimeSpan SnapshotAge { get; }

    /// <summary>Gets a concise failure reason, if promotion did not complete.</summary>
    public string? FailureReason { get; }
}
