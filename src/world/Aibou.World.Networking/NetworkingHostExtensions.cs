using Aibou.Core.Hosting;
using Aibou.Networking;

namespace Aibou.World.Networking;

/// <summary>
/// Provides <see cref="AibouHostBuilder"/> extension methods for registering authoritative server and replicating client networking subsystems.
/// </summary>
public static class NetworkingHostExtensions
{
    /// <summary>
    /// Registers an authoritative server <see cref="ReplicationManager"/>, <see cref="INetTransport"/>, <see cref="NetComponentRegistry"/>, and <see cref="NetTickDriver"/> subsystem on <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">The host builder to configure.</param>
    /// <param name="configure">Optional configuration delegate for <see cref="NetServerOptions"/>.</param>
    /// <returns>The configured <paramref name="builder"/> for fluent chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No <see cref="NetServerOptions.Transport"/> was configured.</exception>
    public static AibouHostBuilder AddNetServer(
        this AibouHostBuilder builder,
        Action<NetServerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new NetServerOptions();
        configure?.Invoke(options);

        INetTransport transport = options.Transport
            ?? throw new InvalidOperationException("NetServerOptions.Transport must be specified when calling AddNetServer.");
        NetComponentRegistry registry = options.Registry ?? NetComponentRegistry.CreateDefault();

        var replication = new ReplicationManager(
            ReplicationRole.Server,
            registry,
            options.MaxNetEntities,
            options.MaxLocalEntities,
            options.MaxConnections,
            options.MaxPacketsPerTick);

        builder.AddSingleton(registry);
        builder.AddSingleton(transport);
        builder.AddSingleton(replication);
        builder.AddSubsystem(_ => new NetTickDriver(
            ReplicationRole.Server,
            transport,
            replication,
            options.TickRateHz,
            options.MaxCatchUpTicksPerFrame));

        return builder;
    }

    /// <summary>
    /// Registers a replicating client <see cref="ReplicationManager"/>, <see cref="INetTransport"/>, <see cref="NetComponentRegistry"/>, and <see cref="NetTickDriver"/> subsystem on <paramref name="builder"/>.
    /// </summary>
    /// <param name="builder">The host builder to configure.</param>
    /// <param name="configure">Optional configuration delegate for <see cref="NetClientOptions"/>.</param>
    /// <returns>The configured <paramref name="builder"/> for fluent chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">No <see cref="NetClientOptions.Transport"/> was configured.</exception>
    public static AibouHostBuilder AddNetClient(
        this AibouHostBuilder builder,
        Action<NetClientOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new NetClientOptions();
        configure?.Invoke(options);

        INetTransport transport = options.Transport
            ?? throw new InvalidOperationException("NetClientOptions.Transport must be specified when calling AddNetClient.");
        NetComponentRegistry registry = options.Registry ?? NetComponentRegistry.CreateDefault();

        var replication = new ReplicationManager(
            ReplicationRole.Client,
            registry,
            options.MaxNetEntities,
            options.MaxLocalEntities,
            maxConnections: 1,
            maxPacketsPerTick: 4);

        builder.AddSingleton(registry);
        builder.AddSingleton(transport);
        builder.AddSingleton(replication);
        builder.AddSubsystem(_ => new NetTickDriver(
            ReplicationRole.Client,
            transport,
            replication,
            options.TickRateHz,
            options.MaxCatchUpTicksPerFrame));

        return builder;
    }
}
