namespace Aibou.Networking.Sharding;

/// <summary>
/// Stable 16-bit identifier for a shard server node in a multi-server MMO deployment.
/// </summary>
/// <param name="Value">The raw shard identifier value (0 is reserved for <see cref="Invalid"/>).</param>
public readonly record struct ShardId(ushort Value)
{
    /// <summary>Gets the sentinel invalid shard identifier.</summary>
    public static ShardId Invalid => default;

    /// <summary>Returns <see langword="true"/> when <see cref="Value"/> is nonzero; it does not check whether the shard is currently registered or reachable.</summary>
    public bool IsValid => Value != 0;

    /// <inheritdoc />
    public override string ToString() => IsValid ? $"Shard({Value})" : "Shard(Invalid)";
}
