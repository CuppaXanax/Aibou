using System.Globalization;
using System.Numerics;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.GameTest.World;

/// <summary>
/// Orchestrates an authoritative headless server world and 1 to 8 isolated client worlds connected over <see cref="InProcessNetTransport"/> with optional deterministic <see cref="NetConditioner"/> impairments, unified tick stepping, and automatic divergence snapshot capture on failure.
/// </summary>
public sealed class MultiplayerGameTestFixture : IDisposable
{
    private readonly MultiplayerClientHandle[] _clients;
    private NetTick _currentNetTick;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiplayerGameTestFixture"/> class.
    /// </summary>
    /// <param name="clientCount">The number of simulated clients to attach (between 1 and 8 inclusive). Defaults to 2.</param>
    /// <param name="testName">The logical name of the test.</param>
    /// <param name="fixedDeltaTime">The fixed simulation timestep in seconds. Defaults to <c>1f / 60f</c>.</param>
    /// <param name="seed">The deterministic seed for simulation and network conditioning. Defaults to 1337.</param>
    /// <param name="serverToClientConditions">Optional network impairment options applied to packets sent from server to clients.</param>
    /// <param name="clientToServerConditions">Optional network impairment options applied to packets sent from clients to the server.</param>
    /// <param name="configureRegistry">Optional callback to register additional custom replicated components on the shared <see cref="NetComponentRegistry"/>.</param>
    /// <param name="maxNetEntities">The maximum number of simultaneously replicated network entities. Defaults to 1024.</param>
    /// <param name="maxLocalEntities">The maximum entity capacity per world. Defaults to 4096.</param>
    /// <param name="maxPacketsPerTick">The maximum MTU packets emitted per connection per tick. Defaults to 16.</param>
    public MultiplayerGameTestFixture(
        int clientCount = 2,
        string testName = "MultiplayerGameTest",
        float fixedDeltaTime = 1f / 60f,
        int seed = 1337,
        NetConditionerOptions? serverToClientConditions = null,
        NetConditionerOptions? clientToServerConditions = null,
        Action<NetComponentRegistry>? configureRegistry = null,
        int maxNetEntities = 1024,
        int maxLocalEntities = 4096,
        int maxPacketsPerTick = 16)
    {
        if (clientCount is < 1 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(clientCount), "MultiplayerGameTestFixture supports between 1 and 8 clients.");
        }

        Registry = NetComponentRegistry.CreateDefault();
        configureRegistry?.Invoke(Registry);

        NetConditionerOptions? c2sOptions = CloneOptions(clientToServerConditions, seedOffset: 0, fallbackSeed: seed);
        NetConditionerOptions? s2cFirstOptions = CloneOptions(serverToClientConditions, seedOffset: 0, fallbackSeed: seed + 1);

        (InProcessNetTransport serverTransport, InProcessNetTransport firstClientTransport) = InProcessNetTransport.CreatePair(
            serverToClientOptions: s2cFirstOptions,
            clientToServerOptions: c2sOptions,
            maxClients: 8);

        ServerTransport = serverTransport;
        ServerWorld = new EntityWorld(maxLocalEntities)
        {
            FixedTimestep = fixedDeltaTime,
        };
        ServerReplication = new ReplicationManager(
            ReplicationRole.Server,
            Registry,
            maxNetEntities: maxNetEntities,
            maxLocalEntities: maxLocalEntities,
            maxConnections: Math.Max(8, clientCount),
            maxPacketsPerTick: maxPacketsPerTick);

        _clients = new MultiplayerClientHandle[clientCount];
        for (int i = 0; i < clientCount; i++)
        {
            InProcessNetTransport clientTransport = i == 0
                ? firstClientTransport
                : serverTransport.AttachClient(CloneOptions(serverToClientConditions, seedOffset: i, fallbackSeed: seed + 1 + i));

            var clientWorld = new EntityWorld(maxLocalEntities)
            {
                FixedTimestep = fixedDeltaTime,
            };
            var clientReplication = new ReplicationManager(
                ReplicationRole.Client,
                Registry,
                maxNetEntities: maxNetEntities,
                maxLocalEntities: maxLocalEntities,
                maxConnections: 1,
                maxPacketsPerTick: maxPacketsPerTick);

            _clients[i] = new MultiplayerClientHandle(i, clientWorld, clientReplication, clientTransport);
        }

        Context = new GameTestContext(testName, fixedDeltaTime, seed);
        Context.OnTick += StepMultiplayerTick;
        Context.OnBeforeFailureSnapshot += CaptureAllHostSnapshots;
    }

    /// <summary>
    /// Gets the shared <see cref="NetComponentRegistry"/> used by the server and all clients.
    /// </summary>
    public NetComponentRegistry Registry { get; }

    /// <summary>
    /// Gets the authoritative server <see cref="EntityWorld"/>.
    /// </summary>
    public EntityWorld ServerWorld { get; }

    /// <summary>
    /// Gets the authoritative server <see cref="ReplicationManager"/>.
    /// </summary>
    public ReplicationManager ServerReplication { get; }

    /// <summary>
    /// Gets the authoritative server <see cref="InProcessNetTransport"/>.
    /// </summary>
    public InProcessNetTransport ServerTransport { get; }

    /// <summary>
    /// Gets the ordered list of attached simulated clients.
    /// </summary>
    public IReadOnlyList<MultiplayerClientHandle> Clients => _clients;

    /// <summary>
    /// Gets the unified deterministic <see cref="GameTestContext"/> driving all hosts.
    /// </summary>
    public GameTestContext Context { get; }

    /// <summary>
    /// Gets the current zero-based simulation tick.
    /// </summary>
    public int CurrentTick => Context.CurrentTick;

    /// <summary>
    /// Gets the current wrapping network replication tick.
    /// </summary>
    public NetTick CurrentNetTick => _currentNetTick;

    /// <summary>
    /// Advances the server, conditioned transports, and all clients by <paramref name="count"/> ticks.
    /// </summary>
    /// <param name="count">The number of ticks to advance.</param>
    public void AdvanceTicks(int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.AdvanceTicks(count);
    }

    /// <summary>
    /// Advances the multiplayer simulation until <paramref name="predicate"/> returns <see langword="true"/> or <paramref name="timeoutTicks"/> elapses.
    /// </summary>
    /// <param name="predicate">The convergence condition to evaluate.</param>
    /// <param name="timeoutTicks">The maximum number of ticks to wait. Defaults to 300.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    public void SucceedWhen(Func<bool> predicate, int timeoutTicks = 300, string? message = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.SucceedWhen(predicate, timeoutTicks, message);
    }

    /// <summary>
    /// Asserts that <paramref name="invariant"/> remains <see langword="true"/> across <paramref name="forTicks"/> ticks.
    /// </summary>
    /// <param name="invariant">The invariant predicate.</param>
    /// <param name="forTicks">The number of ticks to verify.</param>
    /// <param name="message">Optional diagnostic failure message.</param>
    public void AssertAlways(Func<bool> invariant, int forTicks, string? message = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Context.AssertAlways(invariant, forTicks, message);
    }

    /// <summary>
    /// Captures entity position snapshots from the authoritative server and every attached client into <see cref="Context"/>.
    /// </summary>
    public void CaptureAllHostSnapshots()
    {
        if (_disposed)
        {
            return;
        }

        RecordHostWorldSnapshots(ServerWorld, ServerReplication, "Server");
        for (int i = 0; i < _clients.Length; i++)
        {
            MultiplayerClientHandle client = _clients[i];
            string role = string.Create(CultureInfo.InvariantCulture, $"Client{i}");
            RecordHostWorldSnapshots(client.World, client.Replication, role);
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
        Context.OnTick -= StepMultiplayerTick;
        Context.OnBeforeFailureSnapshot -= CaptureAllHostSnapshots;

        for (int i = 0; i < _clients.Length; i++)
        {
            _clients[i].Dispose();
        }

        ServerTransport.Dispose();
        ServerWorld.Dispose();
    }

    private void StepMultiplayerTick(float dt)
    {
        ServerTransport.AdvanceConditioner(dt);
        ServerReplication.ProcessTransportEvents(ServerTransport, ServerWorld);

        ServerWorld.BeginFrame(dt);
        ServerWorld.StepFixed(dt);
        ServerWorld.EndFrame(dt);

        _currentNetTick++;
        ServerReplication.FlushTick(ServerWorld, ServerTransport, _currentNetTick);

        for (int i = 0; i < _clients.Length; i++)
        {
            MultiplayerClientHandle client = _clients[i];
            client.Input.Update(client.RawInput, dt);
            client.Transport.AdvanceConditioner(dt);
            client.Replication.ProcessTransportEvents(client.Transport, client.World);

            client.World.BeginFrame(dt);
            client.World.StepFixed(dt);
            client.World.EndFrame(dt);

            client.Replication.FlushTick(client.World, client.Transport, _currentNetTick);
            client.RawInput.NextFrame();
        }
    }

    private void RecordHostWorldSnapshots(EntityWorld world, ReplicationManager replication, string hostRole)
    {
        ComponentTable<NetTransform3D> netTransforms = world.Table<NetTransform3D>();
        int highWater = world.Registry.HighWaterSlot;

        for (int slot = 0; slot < highWater; slot++)
        {
            if (!world.Registry.TryGetLiveId(slot, out EntityId id))
            {
                continue;
            }

            string name = world.GetName(id);
            if (string.IsNullOrEmpty(name))
            {
                name = replication.EntityMap.TryGetNetId(id, out NetEntityId netId)
                    ? string.Create(CultureInfo.InvariantCulture, $"NetEntity#{netId.Index}")
                    : string.Create(CultureInfo.InvariantCulture, $"Entity#{slot}");
            }

            Vector3 pos = netTransforms.Has(id)
                ? netTransforms.GetRef(id).Position
                : (world.HasTransforms3D ? world.Transforms.GetPositionRef(slot) : Vector3.Zero);

            Context.RecordEntitySnapshot(new GameTestEntitySnapshot(
                Context.CurrentTick,
                hostRole,
                name,
                pos.X,
                pos.Y,
                pos.Z));
        }
    }

    private static NetConditionerOptions? CloneOptions(NetConditionerOptions? source, int seedOffset, int fallbackSeed)
    {
        if (source is null || !source.IsActive)
        {
            return null;
        }

        return new NetConditionerOptions
        {
            LatencyMs = source.LatencyMs,
            JitterMs = source.JitterMs,
            PacketLoss = source.PacketLoss,
            ReorderChance = source.ReorderChance,
            Seed = (source.Seed != 0 ? source.Seed : fallbackSeed) + seedOffset,
        };
    }
}
