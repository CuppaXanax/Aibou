using Aibou.Networking;

namespace Aibou.World.Networking;

/// <summary>
/// Configures server-side networking services registered via <see cref="NetworkingHostExtensions.AddNetServer"/>.
/// </summary>
public sealed class NetServerOptions
{
    /// <summary>
    /// Gets or sets the <see cref="INetTransport"/> instance used by the server host.
    /// </summary>
    public INetTransport? Transport { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="NetComponentRegistry"/> defining replicated component types.
    /// If <see langword="null"/>, <see cref="NetComponentRegistry.CreateDefault"/> is used.
    /// </summary>
    public NetComponentRegistry? Registry { get; set; }

    /// <summary>
    /// Gets or sets the fixed network simulation tick rate in Hz. Defaults to 60.
    /// </summary>
    public int TickRateHz { get; set; } = 60;

    /// <summary>
    /// Gets or sets the maximum number of simultaneously replicated network entities. Defaults to 2048.
    /// </summary>
    public int MaxNetEntities { get; set; } = 2048;

    /// <summary>
    /// Gets or sets the maximum number of host-local ECS entity slots mapped by <see cref="NetEntityMap"/>. Defaults to 131072.
    /// </summary>
    public int MaxLocalEntities { get; set; } = 131072;

    /// <summary>
    /// Gets or sets the maximum number of concurrent client connections. Defaults to 8.
    /// </summary>
    public int MaxConnections { get; set; } = 8;

    /// <summary>
    /// Gets or sets the maximum number of MTU packets sent per connection per fixed tick. Defaults to 16.
    /// </summary>
    public int MaxPacketsPerTick { get; set; } = ReplicationManager.DefaultMaxPacketsPerTick;

    /// <summary>
    /// Gets or sets the maximum number of catch-up fixed ticks executed per frame after a hitch. Defaults to 64.
    /// </summary>
    public int MaxCatchUpTicksPerFrame { get; set; } = 64;
}
