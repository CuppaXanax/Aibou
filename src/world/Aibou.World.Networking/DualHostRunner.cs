using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;

namespace Aibou.World.Networking;

/// <summary>
/// Orchestrates an in-process headless Server <see cref="IAibouHost"/> and Client <see cref="IAibouHost"/> communicating over <see cref="InProcessNetTransport"/>, proving that single-player, listen-server, and dedicated-server modes execute the exact same gameplay and wire serialization pipeline.
/// </summary>
public sealed class DualHostRunner : IDisposable
{
    private readonly JobScheduler? _ownedSharedJobs;
    private bool _started;
    private bool _disposed;

    private DualHostRunner(
        IAibouHost serverHost,
        IAibouHost clientHost,
        InProcessNetTransport serverTransport,
        InProcessNetTransport clientTransport,
        JobScheduler? ownedSharedJobs)
    {
        ServerHost = serverHost;
        ClientHost = clientHost;
        ServerTransport = serverTransport;
        ClientTransport = clientTransport;
        _ownedSharedJobs = ownedSharedJobs;

        ServerWorld = serverHost.Services.GetRequiredService<EntityWorld>();
        ClientWorld = clientHost.Services.GetRequiredService<EntityWorld>();
        ServerReplication = serverHost.Services.GetRequiredService<ReplicationManager>();
        ClientReplication = clientHost.Services.GetRequiredService<ReplicationManager>();
        ServerTickDriver = serverHost.Services.GetRequiredService<NetTickDriver>();
        ClientTickDriver = clientHost.Services.GetRequiredService<NetTickDriver>();
    }

    /// <summary>Gets the headless authoritative server host.</summary>
    public IAibouHost ServerHost { get; }

    /// <summary>Gets the client host.</summary>
    public IAibouHost ClientHost { get; }

    /// <summary>Gets the server <see cref="EntityWorld"/>.</summary>
    public EntityWorld ServerWorld { get; }

    /// <summary>Gets the client <see cref="EntityWorld"/>.</summary>
    public EntityWorld ClientWorld { get; }

    /// <summary>Gets the server <see cref="ReplicationManager"/>.</summary>
    public ReplicationManager ServerReplication { get; }

    /// <summary>Gets the client <see cref="ReplicationManager"/>.</summary>
    public ReplicationManager ClientReplication { get; }

    /// <summary>Gets the server <see cref="InProcessNetTransport"/> endpoint.</summary>
    public InProcessNetTransport ServerTransport { get; }

    /// <summary>Gets the client <see cref="InProcessNetTransport"/> endpoint.</summary>
    public InProcessNetTransport ClientTransport { get; }

    /// <summary>Gets the server <see cref="NetTickDriver"/>.</summary>
    public NetTickDriver ServerTickDriver { get; }

    /// <summary>Gets the client <see cref="NetTickDriver"/>.</summary>
    public NetTickDriver ClientTickDriver { get; }

    /// <summary>
    /// Creates a new <see cref="DualHostRunner"/> wiring a headless server host and a client host over an <see cref="InProcessNetTransport"/> pair.
    /// </summary>
    /// <param name="configureShared">Shared gameplay and world registration invoked identically on both server and client builders.</param>
    /// <param name="configureServer">Optional server-only builder configuration.</param>
    /// <param name="configureClient">Optional client-only builder configuration (for example rendering or audio).</param>
    /// <param name="registry">Optional shared <see cref="NetComponentRegistry"/>; defaults to <see cref="NetComponentRegistry.CreateDefault"/>.</param>
    /// <param name="serverToClientConditioner">Optional impairment options for server-to-client packets.</param>
    /// <param name="clientToServerConditioner">Optional impairment options for client-to-server packets.</param>
    /// <param name="tickRateHz">The fixed simulation tick rate in Hz. Defaults to 60.</param>
    /// <param name="maxNetEntities">Maximum replicated network entities. Defaults to 2048.</param>
    /// <param name="maxPacketsPerTick">Maximum MTU packets emitted per connection per tick. Defaults to 16.</param>
    /// <param name="sharedJobs">Optional shared <see cref="JobScheduler"/> injected into both hosts without duplicating worker pools.</param>
    /// <param name="ownsSharedJobs">Whether this runner should dispose <paramref name="sharedJobs"/> when disposed.</param>
    /// <returns>A ready-to-start <see cref="DualHostRunner"/> instance.</returns>
    public static DualHostRunner Create(
        Action<AibouHostBuilder>? configureShared = null,
        Action<AibouHostBuilder>? configureServer = null,
        Action<AibouHostBuilder>? configureClient = null,
        NetComponentRegistry? registry = null,
        NetConditionerOptions? serverToClientConditioner = null,
        NetConditionerOptions? clientToServerConditioner = null,
        int tickRateHz = 60,
        int maxNetEntities = 2048,
        int maxPacketsPerTick = ReplicationManager.DefaultMaxPacketsPerTick,
        JobScheduler? sharedJobs = null,
        bool ownsSharedJobs = false)
    {
        NetComponentRegistry effectiveRegistry = registry ?? NetComponentRegistry.CreateDefault();
        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) = InProcessNetTransport.CreatePair(
            serverToClientConditioner,
            clientToServerConditioner);

        AibouHostBuilder serverBuilder = AibouHostBuilder.Create();
        AibouHostBuilder clientBuilder = AibouHostBuilder.Create();

        if (sharedJobs is not null)
        {
            serverBuilder.AddSingleton(sharedJobs);
            clientBuilder.AddSingleton(sharedJobs);
        }

        if (configureShared is not null)
        {
            configureShared(serverBuilder);
            configureShared(clientBuilder);
        }
        else
        {
            serverBuilder.AddWorld();
            clientBuilder.AddWorld();
        }

        serverBuilder.AddNetServer(o =>
        {
            o.Transport = serverTransport;
            o.Registry = effectiveRegistry;
            o.TickRateHz = tickRateHz;
            o.MaxNetEntities = maxNetEntities;
            o.MaxPacketsPerTick = maxPacketsPerTick;
        });

        clientBuilder.AddNetClient(o =>
        {
            o.Transport = clientTransport;
            o.Registry = effectiveRegistry;
            o.TickRateHz = tickRateHz;
            o.MaxNetEntities = maxNetEntities;
        });

        configureServer?.Invoke(serverBuilder);
        configureClient?.Invoke(clientBuilder);

        IAibouHost serverHost = serverBuilder.Build();
        IAibouHost clientHost = clientBuilder.Build();

        return new DualHostRunner(
            serverHost,
            clientHost,
            serverTransport,
            clientTransport,
            ownsSharedJobs ? sharedJobs : null);
    }

    /// <summary>
    /// Starts both the server and client hosts.
    /// </summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        ServerHost.Start();
        ClientHost.Start();
        _started = true;
    }

    /// <summary>
    /// Advances the server host and then the client host by <paramref name="deltaTimeSeconds"/>.
    /// </summary>
    /// <param name="deltaTimeSeconds">The elapsed frame duration in seconds.</param>
    public void Tick(double deltaTimeSeconds)
    {
        if (!_started)
        {
            Start();
        }

        ServerHost.Tick(deltaTimeSeconds);
        ClientHost.Tick(deltaTimeSeconds);
    }

    /// <summary>
    /// Runs <paramref name="frameCount"/> synchronized server-then-client frames.
    /// </summary>
    /// <param name="frameCount">The number of frames to execute.</param>
    /// <param name="deltaTimeSeconds">The per-frame duration in seconds.</param>
    public void RunFrames(int frameCount, double deltaTimeSeconds = 1.0 / 60.0)
    {
        if (!_started)
        {
            Start();
        }

        for (int i = 0; i < frameCount; i++)
        {
            ServerHost.Tick(deltaTimeSeconds);
            ClientHost.Tick(deltaTimeSeconds);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        ClientHost.Dispose();
        ServerHost.Dispose();
        ClientTransport.Dispose();
        ServerTransport.Dispose();
        _ownedSharedJobs?.Dispose();
    }
}
