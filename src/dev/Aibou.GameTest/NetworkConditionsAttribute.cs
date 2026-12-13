namespace Aibou.GameTest;

/// <summary>
/// Configures synthetic network impairments (latency, jitter, packet loss, and packet reordering) for a multiplayer game test method.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class NetworkConditionsAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the simulated base one-way latency in milliseconds.
    /// </summary>
    public int LatencyMs { get; set; }

    /// <summary>
    /// Gets or sets the simulated symmetric jitter amplitude in milliseconds.
    /// </summary>
    public int JitterMs { get; set; }

    /// <summary>
    /// Gets or sets the packet drop probability in the range [0, 1].
    /// </summary>
    public float PacketLoss { get; set; }

    /// <summary>
    /// Gets or sets the packet reordering probability in the range [0, 1].
    /// </summary>
    public float ReorderChance { get; set; }
}
