namespace Aibou.World.Networking;

/// <summary>
/// Zero-allocation snapshot of replication quality telemetry collected by <see cref="ReplicationManager"/>,
/// tracking spawn/destroy acknowledgment latencies, bit-budget starvation events, and shared K-baseline eviction fallbacks.
/// </summary>
public readonly struct ReplicationQualityMetrics : IEquatable<ReplicationQualityMetrics>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ReplicationQualityMetrics"/> struct.
    /// </summary>
    /// <param name="spawnAckCount">Total number of object spawn (<c>OpCreate</c>) acknowledgments received.</param>
    /// <param name="maxSpawnLatencyTicks">Maximum ticks elapsed from spawn scheduling to client acknowledgment.</param>
    /// <param name="totalSpawnLatencyTicks">Cumulative sum of spawn acknowledgment latencies in ticks.</param>
    /// <param name="destroyAckCount">Total number of object destroy (<c>OpDestroy</c>) acknowledgments received.</param>
    /// <param name="maxDestroyLatencyTicks">Maximum ticks elapsed from destroy scheduling to client acknowledgment.</param>
    /// <param name="totalDestroyLatencyTicks">Cumulative sum of destroy acknowledgment latencies in ticks.</param>
    /// <param name="starvedObjectEvents">Number of times a dirty object was skipped due to bit budget beyond the starvation threshold.</param>
    /// <param name="baselineEvictionFallbackCount">Number of delta writes that fell back to default baseline due to K-baseline ring eviction.</param>
    /// <param name="forcedRingLossCount">Number of active packets forcibly marked lost due to sent-packet or sent-record ring pressure.</param>
    public ReplicationQualityMetrics(
        long spawnAckCount,
        long maxSpawnLatencyTicks,
        long totalSpawnLatencyTicks,
        long destroyAckCount,
        long maxDestroyLatencyTicks,
        long totalDestroyLatencyTicks,
        long starvedObjectEvents,
        long baselineEvictionFallbackCount,
        long forcedRingLossCount = 0)
    {
        SpawnAckCount = spawnAckCount;
        MaxSpawnLatencyTicks = maxSpawnLatencyTicks;
        TotalSpawnLatencyTicks = totalSpawnLatencyTicks;
        DestroyAckCount = destroyAckCount;
        MaxDestroyLatencyTicks = maxDestroyLatencyTicks;
        TotalDestroyLatencyTicks = totalDestroyLatencyTicks;
        StarvedObjectEvents = starvedObjectEvents;
        BaselineEvictionFallbackCount = baselineEvictionFallbackCount;
        ForcedRingLossCount = forcedRingLossCount;
    }

    /// <summary>Gets the total number of acknowledged object spawns.</summary>
    public long SpawnAckCount { get; }

    /// <summary>Gets the maximum spawn acknowledgment latency in ticks.</summary>
    public long MaxSpawnLatencyTicks { get; }

    /// <summary>Gets the cumulative spawn acknowledgment latency in ticks.</summary>
    public long TotalSpawnLatencyTicks { get; }

    /// <summary>Gets the total number of acknowledged object destroys.</summary>
    public long DestroyAckCount { get; }

    /// <summary>Gets the maximum destroy acknowledgment latency in ticks.</summary>
    public long MaxDestroyLatencyTicks { get; }

    /// <summary>Gets the cumulative destroy acknowledgment latency in ticks.</summary>
    public long TotalDestroyLatencyTicks { get; }

    /// <summary>Gets the number of dirty objects skipped due to bit budget for longer than the configured starvation threshold.</summary>
    public long StarvedObjectEvents { get; }

    /// <summary>Gets the number of delta writes that fell back to the default baseline due to K-baseline ring eviction.</summary>
    public long BaselineEvictionFallbackCount { get; }

    /// <summary>Gets the number of active packets forcibly marked lost due to sent-packet or sent-record ring pressure.</summary>
    public long ForcedRingLossCount { get; }

    /// <inheritdoc />
    public bool Equals(ReplicationQualityMetrics other) =>
        SpawnAckCount == other.SpawnAckCount &&
        MaxSpawnLatencyTicks == other.MaxSpawnLatencyTicks &&
        TotalSpawnLatencyTicks == other.TotalSpawnLatencyTicks &&
        DestroyAckCount == other.DestroyAckCount &&
        MaxDestroyLatencyTicks == other.MaxDestroyLatencyTicks &&
        TotalDestroyLatencyTicks == other.TotalDestroyLatencyTicks &&
        StarvedObjectEvents == other.StarvedObjectEvents &&
        BaselineEvictionFallbackCount == other.BaselineEvictionFallbackCount &&
        ForcedRingLossCount == other.ForcedRingLossCount;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ReplicationQualityMetrics other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SpawnAckCount);
        hash.Add(MaxSpawnLatencyTicks);
        hash.Add(TotalSpawnLatencyTicks);
        hash.Add(DestroyAckCount);
        hash.Add(MaxDestroyLatencyTicks);
        hash.Add(TotalDestroyLatencyTicks);
        hash.Add(StarvedObjectEvents);
        hash.Add(BaselineEvictionFallbackCount);
        hash.Add(ForcedRingLossCount);
        return hash.ToHashCode();
    }

    /// <summary>Determines whether two <see cref="ReplicationQualityMetrics"/> values are equal.</summary>
    public static bool operator ==(ReplicationQualityMetrics left, ReplicationQualityMetrics right) => left.Equals(right);

    /// <summary>Determines whether two <see cref="ReplicationQualityMetrics"/> values are not equal.</summary>
    public static bool operator !=(ReplicationQualityMetrics left, ReplicationQualityMetrics right) => !left.Equals(right);
}
