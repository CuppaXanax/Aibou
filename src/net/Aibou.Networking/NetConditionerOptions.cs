namespace Aibou.Networking;

/// <summary>
/// Configures deterministic synthetic network impairments (packet loss, one-way latency, jitter, and packet reordering) for <see cref="NetConditioner"/> and <see cref="InProcessNetTransport"/>.
/// </summary>
public sealed class NetConditionerOptions
{
    /// <summary>
    /// Gets or sets the packet drop probability in the range [0, 1].
    /// </summary>
    public float PacketLoss { get; set; }

    /// <summary>
    /// Gets or sets the base one-way latency in milliseconds.
    /// </summary>
    public float LatencyMs { get; set; }

    /// <summary>
    /// Gets or sets the uniform symmetric jitter amplitude (± milliseconds) added to <see cref="LatencyMs"/>.
    /// </summary>
    public float JitterMs { get; set; }

    /// <summary>
    /// Gets or sets the probability in the range [0, 1] that a packet receives an extra reorder delay so it arrives out of sequence.
    /// </summary>
    public float ReorderChance { get; set; }

    /// <summary>
    /// Gets or sets the deterministic PRNG seed used for impairment sampling.
    /// </summary>
    public int Seed { get; set; } = 1337;

    /// <summary>
    /// Gets a value indicating whether any impairment is enabled.
    /// </summary>
    public bool IsActive => PacketLoss > 0f || LatencyMs > 0f || JitterMs > 0f || ReorderChance > 0f;
}
