using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

/// <summary>One authority, independently decoded ECS replicas and a packet-only presentation feed.</summary>
internal sealed class MmoArenaNetwork : IDisposable
{
    internal MmoArenaLayout Layout { get; }
    private int Players => Layout.Players;
    private int Entities => Layout.Entities;
    private int FirstCrystal => Layout.FirstCrystal;
    private double Dt => Layout.Dt;
    private const int InputLead = 4;
    private static readonly NetConnectionId ServerId = new(1);
    private readonly EntityWorld _world;
    private readonly EntityId[] _ids;
    private readonly ComponentTable<NetTransform3D> _poses;
    private readonly SpatialInterestGrid _grid;
    private readonly JobScheduler _jobs = new();
    private readonly JobRangeDelegate _stepBots, _drainBots;
    private int _batchStart;
    private readonly PacketBufferPool _pool;
    private readonly ReplicationManager _replication;
    private readonly Endpoint _server;
    private readonly Client[] _clients;
    private readonly NetInputBuffer<Command>[] _inputs;
    private readonly Shot[] _shots;
    private readonly Movement _movement;
    private uint _tick;

    internal View Display { get; }
    internal long ServerTime { get; private set; }
    internal long BotTime { get; private set; }
    internal long FlushTime { get; private set; }
    internal MmoIsland? Island { get; }
    internal long DestroyAcks => _replication.QualityMetrics.DestroyAckCount;
    internal long Recovered { get; private set; }
    internal uint Tick => _tick;

    internal MmoArenaNetwork(MmoArenaLayout layout)
    {
        Layout = layout;
        _world = new EntityWorld(Entities, layout.IsIsland ? WorldSpace.None : WorldSpace.Space3D);
        _grid = new SpatialInterestGrid(layout.NetCapacity, cellSize: layout.Interest / 2);
        _pool = new PacketBufferPool(Math.Max(4096, Players * 8));
        _ids = new EntityId[layout.ActiveEntities];
        _clients = new Client[Players];
        _inputs = new NetInputBuffer<Command>[Players];
        _shots = new Shot[FirstCrystal - Players];
        _movement = new Movement(layout);
        _stepBots = StepBots;
        _drainBots = DrainBots;
        var schema = NetComponentRegistry.CreateDefault(_movement.Codec);
        if (layout.IsIsland)
        {
            schema.Register(new MmoIsland.PropSerializer());
        }
        _replication = new ReplicationManager(ReplicationRole.Server, schema, layout.NetCapacity, Entities,
            Players, maxPacketsPerTick: layout.IsIsland ? 12 : layout.IsShard ? 5 : 8, baselineRingDepth: 8,
            maxInScopePerConnection: layout.ScopeCapacity, sentPacketRingSize: layout.IsIsland ? 256 : 128,
            sentRecordRingCapacity: layout.IsIsland ? 16384 : 4096)
        {
            JobScheduler = _jobs,
            InterestFilter = new SpatialInterestFilter(_grid, Players, frameCountBeforeCulling: 1,
                maxTrackedPerConnection: layout.ScopeCapacity)
        };
        Display = new View(_movement, layout);
        var options = new UdpNetTransportOptions
        {
            MaxConnections = Players,
            EncryptionKey = RandomNumberGenerator.GetBytes(32),
            BufferPool = _pool,
            TimeoutSeconds = 30,
            HeartbeatIntervalSeconds = 2
        };
        try
        {
            _server = new Endpoint(options, serverPort: 0, Players, ReceiveInput, layout);
            var server = _server.Transport;
            // Complete one authenticated join at a time. The server assigns the first
            // free slot, so arrival order (not UDP scheduling) binds player i to i+1.
            for (int i = 0; i < Players; i++)
            {
                _inputs[i] = new();
                var client = _clients[i] = new Client(options, server.LocalPort, i, schema, i == 0 ? Display : null, layout);
                var udp = client.Link.Transport;
                long start = Stopwatch.GetTimestamp();
                while (!udp.IsConnected)
                {
                    _replication.ProcessTransportEvents(server, _world);
                    client.PumpHandshake();
                    if (Stopwatch.GetElapsedTime(start).TotalSeconds >= 5)
                    {
                        throw new TimeoutException($"UDP handshake timed out for arena player {i}.");
                    }
                    Thread.Yield();
                }
                if (!udp.IsEncrypted || !server.IsEncrypted || server.ActivePeerCount != i + 1 ||
                    _replication.ActiveConnectionCount != i + 1)
                {
                    throw new InvalidOperationException($"Unexpected UDP session for arena player {i}.");
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(options.EncryptionKey);
        }
        _poses = _world.Table<NetTransform3D>();
        for (int i = 0; i < layout.ActiveEntities; i++)
        {
            var entity = _world.Spawn();
            _ids[i] = entity.Id;
            // Fixed spawn order defines the arena protocol's player/shot/crystal/drone ID ranges.
            if (_replication.Replicate(entity.Id) != new NetEntityId(i, 1))
            {
                throw new InvalidOperationException("Unexpected arena network ID.");
            }

            var position = i < Players ? layout.Formation(i, 0) : Vector3.Zero;
            _poses.Set(entity.Id, new NetTransform3D(position, Quaternion.Identity));
        }
        if (layout.IsIsland)
        {
            Island = new MmoIsland(layout, _world, _replication, _grid);
        }
    }

    internal readonly record struct Traffic(long Payload, long Sent, long Received, long Dropped)
    {
        // UdpNetTransport's authenticated data framing: 18-byte header + Poly1305 tag.
        internal long FramedBytes => Payload + Sent * (18 + 16);
        internal long IPv4Bytes => FramedBytes + Sent * (20 + 8);
    }

    internal Traffic GetTraffic()
    {
        long bytes = _server.SentBytes, sent = _server.Sent, received = _server.Received, dropped = _server.Drops;
        foreach (var client in _clients)
        {
            bytes += client.Link.SentBytes;
            sent += client.Link.Sent;
            received += client.Link.Received;
            dropped += client.Link.Drops;
        }
        return new Traffic(bytes, sent, received, dropped);
    }

    internal long ClientZeroFramedBytes => _server.ToFirstClient + _clients[0].Link.SentBytes + 34 * _clients[0].Link.Sent;

    private void StepBots(int start, int end, int worker)
    {
        var tick = new NetTick(_tick);
        for (int i = _batchStart + start; i < _batchStart + end; i++)
        {
            _clients[i].Step(i, tick, default, sprint: false, fire: false);
        }
    }

    private void DrainBots(int start, int end, int worker)
    {
        for (int i = start + 1; i <= end; i++)
        {
            _clients[i].Link.DrainSocket();
        }
    }

    internal void Step(Vector2 direction = default, bool sprint = false, bool fire = false)
    {
        var tick = new NetTick(++_tick);
        long start = Stopwatch.GetTimestamp();
        _server.Advance();
        _replication.ProcessTransportEvents(_server, _world);
        ServerTime += Stopwatch.GetTimestamp() - start;

        _clients[0].Step(0, tick, direction, sprint, fire);
        // Drain between bot batches so a thousand simultaneous ACKs and commands
        // don't overflow the OS receive queue. Only the main thread pumps the server.
        for (_batchStart = 1; _batchStart < Players; _batchStart += 128)
        {
            start = Stopwatch.GetTimestamp();
            int count = Math.Min(128, Players - _batchStart);
            if (Layout.LargeWorld)
            {
                _jobs.DispatchParallelFor(count, 16, _stepBots, adaptiveInlineThreshold: 16);
            }
            else
            {
                StepBots(0, count, 0);
            }
            BotTime += Stopwatch.GetTimestamp() - start;
            if (_batchStart + count < Players)
            {
                start = Stopwatch.GetTimestamp();
                _server.DrainSocket();
                ServerTime += Stopwatch.GetTimestamp() - start;
            }
        }

        long now = Stopwatch.GetTimestamp();
        _server.DrainSocket();
        Simulate(tick);
        Island?.Damage();
        if (_tick % Layout.SnapshotPeriod == 0)
        {
            long flush = Stopwatch.GetTimestamp();
            _replication.FlushTick(_world, _server, tick);
            FlushTime += Stopwatch.GetTimestamp() - flush;
            Island?.SleepAfterFlush();
        }

        if (_tick % Layout.RadarPeriod == 0)
        {
            BroadcastRadar(tick);
        }

        ServerTime += Stopwatch.GetTimestamp() - now;

        // Charge receive syscalls, authentication and queuing to the receiving side.
        // Enqueue at this tick's clock; delivery begins only on a subsequent Advance.
        _clients[0].Link.DrainSocket();
        start = Stopwatch.GetTimestamp();
        if (Layout.LargeWorld && Players > 1)
        {
            _jobs.DispatchParallelFor(Players - 1, 16, _drainBots, adaptiveInlineThreshold: 16);
        }
        else
        {
            DrainBots(0, Players - 1, 0);
        }
        BotTime += Stopwatch.GetTimestamp() - start;
    }

    private void ReceiveInput(NetTransportEvent ev)
    {
        var reader = new NetBitReader(ev.Packet.Payload);
        int inserted = _inputs[ev.ConnectionId.Value - 1].ReadRedundantPacket(ref reader);
        // FIFO delivery, one new command per datagram. Extra unseen, still usable ticks
        // are actual missing input datagrams recovered from redundant history.
        if (inserted > 1)
        {
            Recovered += inserted - 1;
        }
    }

    private void Simulate(NetTick tick)
    {
        // Exercise bulk AoI exits during join to reserve deferred despawn queues.
        // Repeat on the shard because clients can lose an entire exit packet.
        uint joinTick = Layout.LargeWorld && _tick > 30 ? _tick - 30 : _tick;
        float radius = joinTick <= 18 ? Layout.Interest + 6 : Layout.Interest;
        if (Layout.LargeWorld && joinTick is > 18 and <= 24)
        {
            radius = Layout.Interest / 2;
        }

        for (int i = 0; i < Players; i++)
        {
            _inputs[i].TryConsume(tick, out var input);
            ref var pose = ref _poses.GetRef(_ids[i]);
            _movement.Step(pose, input, (float)Dt, out var next);
            pose = next;
            var p = pose.Position;
            var connection = new NetConnectionId((uint)i + 1);
            _replication.SetConnectionView(connection, new NetConnectionView(connection, p.X, p.Z, radius));
            _grid.UpdatePosition(i, p.X, p.Z);
            if (input.Fire)
            {
                int slot = i * 2 + (int)((_tick / Layout.TickRate) & 1);
                Vector3 velocity = Vector3.Transform(Vector3.UnitZ, pose.Rotation) * 10 - (p - Layout.Center(i)) * .55f;
                _shots[slot] = new Shot(_tick, p + Vector3.UnitY, velocity);
            }
        }

        float t = _tick * (float)Dt;
        for (int i = Players; i < Layout.ActiveEntities; i++)
        {
            Vector3 p;
            if (i < FirstCrystal)
            {
                ref readonly var shot = ref _shots[i - Players];
                float age = (_tick - shot.Start) * (float)Dt;
                if (shot.Start == 0 || age >= 2)
                {
                    _grid.Remove(i);
                    continue;
                }
                p = shot.Origin + shot.Velocity * age + Vector3.UnitY * (age * (6 - 3.2f * age));
            }
            else
            {
                float r = 30 * MathF.Sqrt((i - FirstCrystal + .5f) / (Layout.ActiveEntities - FirstCrystal));
                float a = i * 2.399963f;
                float y = .54f + .21f * MathF.Sin(t * 3 + i);
                if (Layout.IsIsland)
                {
                    a += t * .19f;
                    y = 3.5f + 3 * MathF.Sin(t * .9f + i);
                }
                if (i >= Layout.FirstDrone)
                {
                    r = 4 + i % 26;
                    a += t * (i % 2 == 0 ? .32f : -.24f);
                    y = 2.8f + 1.5f * MathF.Sin(t * 2 + i);
                }
                p = Layout.Center(i % Players) + new Vector3(MathF.Sin(a) * r, y, MathF.Cos(a) * r);
            }
            _poses.GetRef(_ids[i]).Position = p;
            _grid.UpdatePosition(i, p.X, p.Z);
        }
    }

    // Only the shard's spectator HUD subscribes to the 2 Hz world map. Chunk by
    // player ID so losing one MTU never invalidates the rest of the map.
    private void BroadcastRadar(NetTick tick)
    {
        Span<byte> bytes = stackalloc byte[PacketBufferPool.SafePayloadBudget];
        const int chunk = (PacketBufferPool.SafePayloadBudget - 8) / 3;
        float extent = Layout.HalfExtent;
        for (int first = 0; first < Players; first += chunk)
        {
            var writer = new NetBitWriter(bytes);
            writer.WriteUInt32(tick.Value);
            writer.WriteUInt16((ushort)_replication.EntityMap.Count);
            if (Layout.LargeWorld)
            {
                writer.WriteUInt16((ushort)first);
            }
            int end = Math.Min(Players, first + chunk);
            for (int i = first; i < end; i++)
            {
                Vector3 p = _poses.GetRef(_ids[i]).Position;
                writer.WriteQuantizedFloat(p.X, -extent, extent, Layout.RadarBits);
                writer.WriteQuantizedFloat(p.Z, -extent, extent, Layout.RadarBits);
            }
            int size = writer.Flush();
            int recipients = Layout.LargeWorld ? 1 : Players;
            for (uint i = 1; i <= recipients; i++)
            {
                _server.TrySend(new NetConnectionId(i), NetChannelKind.Control, bytes[..size]);
            }
        }
    }

    internal void Verify()
    {
        if (_server.Transport.ActivePeerCount != Players || _server.Transport.RejectedPacketCount != 0 ||
            _replication.ActiveConnectionCount != Players || _replication.EntityMap.Count != Entities ||
            _world.Registry.ActiveCount != Entities || _poses.Count != Entities ||
            _replication.PacketsDropped != 0 || _replication.QualityMetrics.ForcedRingLossCount != 0 ||
            Display.EntityCount != Entities || Display.CorrectionsMeasured == 0 ||
            Display.RadarPlayers != Players || Display.ScopedPlayers == 0 ||
            (!Layout.IsShard && Display.ScopedPlayers >= Players))
        {
            throw new InvalidOperationException($"Incomplete MMO tick {_tick}: {_server.Transport.ActivePeerCount} peers, {_server.Transport.RejectedPacketCount} rejected, " +
                $"{_replication.ActiveConnectionCount} replication connections, {_replication.EntityMap.Count} bindings, {_world.Registry.ActiveCount} live, {_poses.Count} poses, " +
                $"{_replication.PacketsDropped} dropped, {_replication.QualityMetrics.ForcedRingLossCount} forced ring losses, " +
                $"{Display.EntityCount} reported actors, {Display.RadarPlayers} radar, {Display.ScopedPlayers} in AoI, {Display.CorrectionsMeasured} corrections.");
        }
        if (Island is not null && (Island.Count != MmoIsland.PropCount || Display.PropCount == 0 ||
            Display.DamageReceived == 0 || _grid.Count != Entities || Island.Rebuilds == 0 || DestroyAcks == 0))
        {
            throw new InvalidOperationException($"Incomplete island: {Island.Count} props, {Display.PropCount} scoped, {Display.DamageReceived} health changes, " +
                $"{_grid.Count} in grid, {Island.Rebuilds} rebuilds, {DestroyAcks} destroy ACKs.");
        }

        for (int i = 0; i < Players; i++)
        {
            if (Layout.IsShard && Display.Scoped[i] != (i < Layout.LocalCapacity))
            {
                throw new InvalidOperationException($"Unexpected shard player {i} scope, {Display.ScopedPlayers} in AoI.");
            }

            if (_inputs[i].ConsumedCount == 0 || !_clients[i].Ready)
            {
                throw new InvalidOperationException($"Client {i} failed to exchange inputs and snapshots.");
            }
        }
    }

    // Diagnostic only: repeat the real, unchanged-world poll after all measured work.
    internal double ProbeIdlePollMs()
    {
        const int samples = 30;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++)
        {
            _replication.PollWorld(_world, new NetTick(_tick));
        }
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds / samples;
    }

    public void Dispose()
    {
        foreach (var client in _clients)
        {
            client?.Dispose();
        }

        _server?.Dispose();
        _pool.Dispose();
        _world.Dispose();
        _jobs.Dispose();
    }

    private readonly record struct Shot(uint Start, Vector3 Origin, Vector3 Velocity);

    internal readonly record struct Command(short X, short Z, bool Fire) : INetInputCommand<Command>
    {
        internal Vector3 Velocity => new(X * .001f, 0, Z * .001f);
        public static void Write(ref NetBitWriter writer, in Command command)
        {
            writer.WriteUInt16(unchecked((ushort)command.X));
            writer.WriteUInt16(unchecked((ushort)command.Z));
            writer.WriteBool(command.Fire);
        }

        public static bool TryRead(ref NetBitReader reader, out Command command)
        {
            command = new(unchecked((short)reader.ReadUInt16()), unchecked((short)reader.ReadUInt16()), reader.ReadBool());
            return !reader.HasError;
        }
    }

    internal sealed class Movement(MmoArenaLayout layout) : IPredictedSimulation<Command, NetTransform3D>
    {
        internal readonly NetTransform3DSerializer Codec = layout.LargeWorld
            ? new(new(-800, -8, -800), new(800, 8, 800), 20)
            : new(new(-48, -8, -48), new(48, 8, 48), 16);

        public void Step(in NetTransform3D state, in Command input, float dt, out NetTransform3D next)
        {
            Vector3 v = input.Velocity;
            Vector3 p = state.Position + v * dt;
            if (p.LengthSquared() > 900 && (!layout.LargeWorld || state.Position.LengthSquared() < 10000))
            {
                p = Vector3.Normalize(p) * 30;
            }

            var q = v == default ? state.Rotation : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(v.X, v.Z));
            next = new NetTransform3D(p, q);
        }

        public void QuantizeState(in NetTransform3D state, out NetTransform3D quantized) =>
            Codec.Quantize(state, out quantized);

        public bool AreStatesWithinTolerance(in NetTransform3D predicted, in NetTransform3D authoritative,
            out Vector3 positionError, out Quaternion rotationError)
        {
            positionError = predicted.Position - authoritative.Position;
            rotationError = predicted.Rotation * Quaternion.Conjugate(authoritative.Rotation);
            return positionError.LengthSquared() < 1e-6f && MathF.Abs(rotationError.W) > .9999f;
        }
    }

    // Replication owns server-bound control (ACK) and client-bound unreliable (snapshot)
    // packets. Route the other direction/channel pairs to game code on the same lossy link.
    private sealed class Endpoint(UdpNetTransportOptions options, int serverPort, int index,
        Action<NetTransportEvent>? receive, MmoArenaLayout layout) : INetTransport
    {
        private readonly NetConditioner[] _inbound = CreateQueues(layout, serverPort, index);
        private int _readQueue;

        private static NetConditioner[] CreateQueues(MmoArenaLayout layout, int port, int index)
        {
            // Per-peer inbound queues avoid cross-client head-of-line blocking
            // and quadratic delay-queue scans on the shard server.
            var queues = new NetConditioner[port == 0 && layout.LargeWorld ? layout.Players : 1];
            for (int i = 0; i < queues.Length; i++)
            {
                queues[i] = new NetConditioner(new NetConditionerOptions
                {
                    LatencyMs = 25, JitterMs = 10, PacketLoss = .02f, Seed = unchecked(9173 + (index + i) * 104729)
                }, capacity: port != 0 ? 64 : layout.LargeWorld ? 16 : 1024);
            }
            return queues;
        }

        internal UdpNetTransport Transport { get; } = serverPort == 0
            ? UdpNetTransport.CreateServer(IPAddress.Loopback, port: 0, options)
            : UdpNetTransport.CreateClient(IPAddress.Loopback, serverPort, options);
        internal long SentBytes { get; private set; }
        internal long Sent { get; private set; }
        internal long Received { get; private set; }
        internal long ToFirstClient { get; private set; }
        internal long Drops { get; private set; }
        internal Action<NetTick>? BeforeSnapshot;
        public bool IsServer => Transport.IsServer;
        public PacketBufferPool BufferPool => Transport.BufferPool;
        public void Disconnect(NetConnectionId id) => Transport.Disconnect(id);
        public void Dispose()
        {
            foreach (var queue in _inbound)
            {
                queue.Dispose();
            }
            Transport.Dispose();
        }

        internal void Advance()
        {
            _readQueue = 0;
            foreach (var queue in _inbound)
            {
                queue.Advance(layout.Dt);
            }
        }

        internal void DrainSocket()
        {
            while (Transport.TryPollEvent(out var ev))
            {
                if (ev.Kind != NetTransportEventKind.Data)
                {
                    throw new InvalidOperationException($"Arena UDP session changed during play: {ev.Kind}.");
                }
                // Every packet pays sendto, recvfrom and AEAD before synthetic loss.
                // Enqueue takes ownership, including releasing dropped pooled buffers.
                Received++;
                int queue = _inbound.Length == 1 ? 0 : (int)ev.ConnectionId.Value - 1;
                if (!_inbound[queue].Enqueue(ev.ConnectionId, ev.Channel, ev.Packet))
                {
                    Drops++;
                }
            }
        }

        public bool TrySend(NetConnectionId id, NetChannelKind channel, ReadOnlySpan<byte> payload)
        {
            if (!Transport.TrySend(id, channel, payload))
            {
                throw new InvalidOperationException($"UDP send failed on arena socket {Transport.LocalPort}.");
            }
            Sent++;
            SentBytes += payload.Length;
            if (id.Value == 1)
            {
                ToFirstClient += payload.Length + 34;
            }
            return true;
        }

        public bool TryPollEvent(out NetTransportEvent ev)
        {
            while (_readQueue < _inbound.Length)
            {
                if (!_inbound[_readQueue].TryDequeueReady(out ev))
                {
                    _readQueue++;
                    continue;
                }
                if (ev.Channel == (IsServer ? NetChannelKind.Control : NetChannelKind.Unreliable))
                {
                    if (BeforeSnapshot is not null)
                    {
                        var reader = new NetBitReader(ev.Packet.Payload);
                        if (NetPacketHeader.TryRead(ref reader, out var header))
                        {
                            BeforeSnapshot(new NetTick(header.Tick));
                        }
                    }
                    return true;
                }
                try { receive?.Invoke(ev); }
                finally { ev.Packet.Release(); }
            }
            ev = default;
            return false;
        }
    }

    private sealed class Client : IDisposable
    {
        private readonly EntityWorld _world;
        private readonly MmoArenaLayout _layout;
        private readonly PacketBufferPool? _localPool;
        private readonly ReplicationManager _replication;
        private readonly NetInputBuffer<Command> _history = new();
        private readonly View? _display;
        private NetTick _pending;
        internal readonly Endpoint Link;
        internal bool Ready => Link.Transport.IsConnected && Link.Transport.RejectedPacketCount == 0 &&
            _replication.ActiveConnectionCount == 1 && _replication.PacketsDropped == 0 &&
            _replication.ReplicatedEntityCount > 0 && _replication.PacketsSent > 0 &&
            _world.Registry.ActiveCount == _replication.ReplicatedEntityCount;

        internal Client(UdpNetTransportOptions options, int serverPort, int index, NetComponentRegistry registry, View? display,
            MmoArenaLayout layout)
        {
            _layout = layout;
            _world = new EntityWorld(layout.ScopeCapacity, WorldSpace.None);
            _display = display;
            if (layout.LargeWorld)
            {
                // Receive buffers remain owned by one bot across parallel decode jobs.
                _localPool = new PacketBufferPool(64);
                options.BufferPool = _localPool;
            }
            Link = new Endpoint(options, serverPort, index, display is null ? null : display.Radar, layout);
            if (display is not null)
            {
                Link.BeforeSnapshot = BeginSnapshot;
            }

            _replication = new ReplicationManager(ReplicationRole.Client, registry, layout.NetCapacity, layout.ScopeCapacity,
                maxConnections: 1, maxPacketsPerTick: 1, baselineRingDepth: layout.LargeWorld ? 1 : 4,
                maxInScopePerConnection: layout.ScopeCapacity, sentRecordRingCapacity: layout.LargeWorld ? 1024 : 4096);
        }

        internal void PumpHandshake() => _replication.ProcessTransportEvents(Link.Transport, _world);

        private void BeginSnapshot(NetTick tick)
        {
            if (_pending != tick)
            {
                FinishSnapshot();
            }

            _pending = tick;
        }

        private void FinishSnapshot()
        {
            if (_pending == default)
            {
                return;
            }

            _display!.Read(_pending, _replication.EntityMap, _world.Table<NetTransform3D>(), _history);
            _pending = default;
        }

        internal void Step(int i, NetTick tick, Vector2 manual, bool sprint, bool fire)
        {
            Link.Advance();
            float dt = (float)_layout.Dt;
            _world.BeginFrame(dt);
            _replication.ProcessTransportEvents(Link, _world);
            _world.EndFrame(dt); // Commit deferred despawns before slots re-enter interest.
            FinishSnapshot();
            if (_layout.IsIsland && _display is not null)
            {
                _display.ReadProps(_world);
            }
            _replication.FlushTick(_world, Link, tick);

            NetTick future = tick.Add(_layout.TickRate == 30 ? 3u : InputLead);
            float t = future.Value * dt;
            Vector3 target = _layout.Formation(i, t + .45f);
            Vector3 current = _replication.EntityMap.TryGetEntity(new NetEntityId(i, 1), out var local)
                ? _world.Table<NetTransform3D>().GetRef(local).Position : _layout.Formation(i, t);
            Vector3 v = target - current;
            v.Y = 0;
            if (v.LengthSquared() > 1e-6f)
            {
                v = Vector3.Normalize(v);
            }

            uint phase = (future.Value * (_layout.TickRate == 30 ? 2u : 1u) + (uint)i * 17) % 150;
            if (phase is >= 65 and < 74)
            {
                v = new Vector3(-v.Z, 0, v.X);
            }

            v *= phase < 11 ? 9 : 3.3f;
            if (manual != default)
            {
                v = Vector3.Normalize(new Vector3(manual.X, 0, manual.Y)) * (sprint ? 9 : 4);
            }

            var cmd = new Command((short)(v.X * 1000), (short)(v.Z * 1000),
                (future.Value + (uint)i * 13) % _layout.TickRate == 0 || fire && future.Value % 10 == 0);
            _history.Push(future, cmd);
            _display?.Predict(future, cmd);
            Span<byte> bytes = stackalloc byte[32];
            var writer = new NetBitWriter(bytes);
            _history.WriteRedundantPacket(ref writer, future, 3);
            Link.TrySend(ServerId, NetChannelKind.Unreliable, bytes[..writer.Flush()]);
        }

        public void Dispose()
        {
            Link.Dispose();
            _localPool?.Dispose();
            _world.Dispose();
        }
    }

    internal sealed class View(Movement movement, MmoArenaLayout layout)
    {
        internal MmoArenaLayout Layout => layout;
        private readonly PredictionController<Command, NetTransform3D> _prediction = new(movement, (float)layout.Dt);
        private readonly InterpolationController _remote = new(layout.ActiveEntities, 12, layout.IsIsland ? 4 : 6, 3);
        private readonly InterpolationController _radar = new(layout.Players, 8, layout.RadarPeriod + 3, layout.RadarPeriod);
        private readonly NetTransform3D[] _received = new NetTransform3D[layout.ActiveEntities];
        private readonly bool[] _onRadar = new bool[layout.Players];
        private bool _initialized;
        internal readonly bool[] Scoped = new bool[layout.ActiveEntities];
        internal readonly NetTransform3D[] Poses = new NetTransform3D[layout.ActiveEntities];
        internal readonly record struct PropSample(EntityId Id, NetTransform3D Pose, MmoIsland.Prop Prop);
        internal readonly PropSample[] Props = layout.IsIsland ? new PropSample[layout.ScopeCapacity] : [];
        internal int PropCount { get; private set; }
        internal long DamageReceived { get; private set; }
        internal int EntityCount { get; private set; }
        internal int ScopedPlayers { get; private set; }
        internal int RadarPlayers { get; private set; }
        internal long CorrectionsMeasured { get; private set; }
        internal double ErrorCm { get; private set; }

        internal void Radar(NetTransportEvent ev)
        {
            var reader = new NetBitReader(ev.Packet.Payload);
            var tick = new NetTick(reader.ReadUInt32());
            EntityCount = reader.ReadUInt16();
            int first = layout.LargeWorld ? reader.ReadUInt16() : 0;
            int end = Math.Min(layout.Players, first + reader.RemainingBits / (layout.RadarBits * 2));
            float extent = layout.HalfExtent;
            for (int i = first; i < end; i++)
            {
                var pos = new Vector3(reader.ReadQuantizedFloat(-extent, extent, layout.RadarBits), 0,
                    reader.ReadQuantizedFloat(-extent, extent, layout.RadarBits));
                if (!_onRadar[i])
                {
                    _onRadar[i] = true;
                    RadarPlayers++;
                }
                var id = new NetEntityId(i, 1);
                _radar.TrySample(id, tick.Value + 3, out var last, out _);
                var d = pos - last;
                _radar.RecordSnapshot(id, tick, pos, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(d.X, d.Z)));
            }
        }

        internal void ReadProps(EntityWorld client)
        {
            var props = client.Table<MmoIsland.Prop>();
            var poses = client.Table<NetTransform3D>();
            PropCount = props.Count;
            for (int i = 0; i < Props.Length; i++)
            {
                if (Props[i].Id.IsValid && !client.IsAlive(Props[i].Id))
                {
                    Props[i] = default;
                }
            }
            foreach (var id in props.Entities)
            {
                ref var sample = ref Props[id.SlotIndex];
                var prop = props.GetRef(id);
                if (sample.Id == id && prop.Health < sample.Prop.Health)
                {
                    DamageReceived++;
                }
                sample = new(id, poses.GetRef(id), prop);
            }
        }

        internal void Read(NetTick tick, NetEntityMap map, ComponentTable<NetTransform3D> poses, NetInputBuffer<Command> history)
        {
            ScopedPlayers = 0;
            for (int i = 0; i < layout.ActiveEntities; i++)
            {
                var id = new NetEntityId(i, 1);
                if (!map.TryGetEntity(id, out var local))
                {
                    if (Scoped[i])
                    {
                        _remote.RemoveEntity(id);
                    }

                    Scoped[i] = false;
                    continue;
                }
                if (i < layout.Players)
                {
                    ScopedPlayers++;
                }

                var pose = poses.GetRef(local);
                if (Scoped[i] && pose == _received[i])
                {
                    continue; // Not included in this delta packet.
                }

                if (i >= layout.Players && i < layout.FirstCrystal &&
                    Vector3.DistanceSquared(_received[i].Position, pose.Position) > 16)
                {
                    _remote.RemoveEntity(id); // Reused projectile slot, not a continuous trajectory.
                }

                Scoped[i] = true;
                _received[i] = pose;
                if (i != 0)
                {
                    _remote.RecordSnapshot(id, tick, pose.Position, pose.Rotation);
                    continue;
                }
                if (!_initialized)
                {
                    _initialized = true;
                    _prediction.Initialize(tick, pose);
                    for (NetTick n = tick.Add(1); !n.IsNewerThan(history.LatestTick); n = n.Add(1))
                    {
                        history.TryGet(n, out var past);
                        _prediction.PredictTick(n, past);
                    }
                }
                else if (_prediction.TryGetPredictedState(tick, out var predicted))
                {
                    ErrorCm += Vector3.Distance(predicted.Position, pose.Position) * 100;
                    CorrectionsMeasured++;
                    _prediction.Reconcile(tick, pose);
                }
            }
        }

        internal void Predict(NetTick tick, Command command)
        {
            if (!_initialized)
            {
                return;
            }

            _prediction.PredictTick(tick, command);
            _prediction.DecayVisualError((float)layout.Dt);
        }

        internal void Sample(double tick)
        {
            var own = _prediction.CurrentState;
            if (layout.LargeWorld && _initialized &&
                _prediction.TryGetPredictedState(new NetTick(_prediction.CurrentTick.Value - 1), out var previous))
            {
                float alpha = (float)(tick - Math.Floor(tick));
                own = new(Vector3.Lerp(previous.Position, own.Position, alpha),
                    Quaternion.Slerp(previous.Rotation, own.Rotation, alpha));
            }
            Poses[0] = new(own.Position + _prediction.VisualPositionError, _prediction.VisualRotationError * own.Rotation);
            for (int i = 1; i < layout.ActiveEntities; i++)
            {
                if (!Scoped[i] && i >= layout.Players)
                {
                    continue;
                }

                var controller = Scoped[i] ? _remote : _radar;
                if (controller.TrySample(new NetEntityId(i, 1), tick, out var p, out var q))
                {
                    Poses[i] = new(p, q);
                }
            }
        }
    }
}
