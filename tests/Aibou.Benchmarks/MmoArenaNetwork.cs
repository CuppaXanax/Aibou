using System.Diagnostics;
using System.Net;
using System.Numerics;
using System.Security.Cryptography;
using Aibou.Core.Jobs;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

/// <summary>One authority, 100 independently decoded ECS replicas and a packet-only presentation feed.</summary>
internal sealed class MmoArenaNetwork : IDisposable
{
    internal const int Players = 100, FirstCrystal = Players * 3, FirstDrone = 800, Entities = 1024;
    internal const float Radius = 32, Interest = 14;
    internal const double Dt = 1.0 / 60;
    private const int InputLead = 4;
    private static readonly NetConnectionId ServerId = new(1);
    private readonly EntityWorld _world = new(Entities);
    private readonly EntityId[] _ids = new EntityId[Entities];
    private readonly ComponentTable<NetTransform3D> _poses;
    private readonly SpatialInterestGrid _grid = new(Entities, cellSize: 7);
    private readonly JobScheduler _jobs = new();
    private readonly PacketBufferPool _pool = new(4096);
    private readonly ReplicationManager _replication;
    private readonly Endpoint _server;
    private readonly Client[] _clients = new Client[Players];
    private readonly NetInputBuffer<Command>[] _inputs = new NetInputBuffer<Command>[Players];
    private readonly Shot[] _shots = new Shot[FirstCrystal - Players];
    private readonly Movement _movement = new();
    private uint _tick;

    internal View Display { get; }
    internal long ServerTime { get; private set; }
    internal long BotTime { get; private set; }
    internal long Recovered { get; private set; }
    internal uint Tick => _tick;

    internal MmoArenaNetwork()
    {
        var schema = NetComponentRegistry.CreateDefault(_movement.Codec);
        _replication = new ReplicationManager(ReplicationRole.Server, schema, Entities, Entities,
            Players, maxPacketsPerTick: 8, baselineRingDepth: 8, maxInScopePerConnection: Entities)
        {
            JobScheduler = _jobs,
            InterestFilter = new SpatialInterestFilter(_grid, Players, frameCountBeforeCulling: 1,
                maxTrackedPerConnection: Entities)
        };
        Display = new View(_movement);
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
            _server = new Endpoint(options, serverPort: 0, Players, ReceiveInput);
            var server = _server.Transport;
            // Complete one authenticated join at a time. The server assigns the first
            // free slot, so arrival order (not UDP scheduling) binds player i to i+1.
            for (int i = 0; i < Players; i++)
            {
                _inputs[i] = new();
                var client = _clients[i] = new Client(options, server.LocalPort, i, schema, i == 0 ? Display : null);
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
        for (int i = 0; i < Entities; i++)
        {
            var entity = _world.Spawn();
            _ids[i] = entity.Id;
            // Fixed spawn order defines the arena protocol's player/shot/crystal/drone ID ranges.
            if (_replication.Replicate(entity.Id) != new NetEntityId(i, 1))
            {
                throw new InvalidOperationException("Unexpected arena network ID.");
            }

            var position = i < Players ? Formation(i, 0) : Vector3.Zero;
            _poses.Set(entity.Id, new NetTransform3D(position, Quaternion.Identity));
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

    internal void Step(Vector2 direction = default, bool sprint = false, bool fire = false)
    {
        var tick = new NetTick(++_tick);
        long start = Stopwatch.GetTimestamp();
        _server.Advance();
        _replication.ProcessTransportEvents(_server, _world);
        ServerTime += Stopwatch.GetTimestamp() - start;

        _clients[0].Step(0, tick, direction, sprint, fire);
        start = Stopwatch.GetTimestamp();
        for (int i = 1; i < Players; i++)
        {
            _clients[i].Step(i, tick, default, sprint: false, fire: false);
        }

        long now = Stopwatch.GetTimestamp();
        BotTime += now - start;

        _server.DrainSocket();
        Simulate(tick);
        if (_tick % 3 == 0)
        {
            _replication.FlushTick(_world, _server, tick);
        }

        if (_tick % 6 == 0)
        {
            BroadcastRadar(tick);
        }

        ServerTime += Stopwatch.GetTimestamp() - now;

        // Charge receive syscalls, authentication and queuing to the receiving side.
        // Enqueue at this tick's clock; delivery begins only on a subsequent Advance.
        _clients[0].Link.DrainSocket();
        start = Stopwatch.GetTimestamp();
        for (int i = 1; i < Players; i++)
        {
            _clients[i].Link.DrainSocket();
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

    private static Vector3 Formation(int i, float t)
    {
        int squad = i / 5, member = i % 5;
        float r = 6 + 5.5f * (squad % 4);
        float theta = squad * 2.399963f + t * (squad % 2 == 0 ? 3.1f : -3.1f) / r;
        float offset = member == 0 ? 0 : 1.6f;
        return new Vector3(r * MathF.Sin(theta) + offset * MathF.Sin(member * MathF.PI / 2), 0,
            r * MathF.Cos(theta) + offset * MathF.Cos(member * MathF.PI / 2));
    }

    private void Simulate(NetTick tick)
    {
        for (int i = 0; i < Players; i++)
        {
            _inputs[i].TryConsume(tick, out var input);
            ref var pose = ref _poses.GetRef(_ids[i]);
            _movement.Step(pose, input, (float)Dt, out var next);
            pose = next;
            var p = pose.Position;
            var connection = new NetConnectionId((uint)i + 1);
            // A wider join view exercises a bulk AOI exit during warmup. This grows each
            // client world's deferred-despawn queue before ordinary interest churn.
            float radius = _tick <= 18 ? Interest + 6 : Interest;
            _replication.SetConnectionView(connection, new NetConnectionView(connection, p.X, p.Z, radius));
            _grid.UpdatePosition(i, p.X, p.Z);
            if (input.Fire)
            {
                int slot = i * 2 + (int)((_tick / 60) & 1);
                Vector3 velocity = Vector3.Transform(Vector3.UnitZ, pose.Rotation) * 10 - p * .55f;
                _shots[slot] = new Shot(_tick, p + Vector3.UnitY, velocity);
            }
        }

        float t = _tick * (float)Dt;
        for (int i = Players; i < Entities; i++)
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
                float r = 30 * MathF.Sqrt((i - FirstCrystal + .5f) / (Entities - FirstCrystal));
                float a = i * 2.399963f;
                float y = .54f + .21f * MathF.Sin(t * 3 + i);
                if (i >= FirstDrone)
                {
                    r = 4 + i % 26;
                    a += t * (i % 2 == 0 ? .32f : -.24f);
                    y = 2.8f + 1.5f * MathF.Sin(t * 2 + i);
                }
                p = new Vector3(MathF.Sin(a) * r, y, MathF.Cos(a) * r);
            }
            _poses.GetRef(_ids[i]).Position = p;
            _grid.UpdatePosition(i, p.X, p.Z);
        }
    }

    // A separate, coarse 10 Hz minimap feed keeps distant blips available without
    // bypassing AoI or giving the renderer access to the authoritative world.
    private void BroadcastRadar(NetTick tick)
    {
        Span<byte> bytes = stackalloc byte[512];
        var writer = new NetBitWriter(bytes);
        writer.WriteUInt32(tick.Value);
        writer.WriteUInt16((ushort)_replication.ReplicatedEntityCount);
        for (int i = 0; i < Players; i++)
        {
            Vector3 p = _poses.GetRef(_ids[i]).Position;
            writer.WriteQuantizedFloat(p.X, -Radius, Radius, 10);
            writer.WriteQuantizedFloat(p.Z, -Radius, Radius, 10);
        }
        int size = writer.Flush();
        for (uint i = 1; i <= Players; i++)
        {
            _server.TrySend(new NetConnectionId(i), NetChannelKind.Control, bytes[..size]);
        }
    }

    internal void Verify()
    {
        if (_server.Transport.ActivePeerCount != Players || _server.Transport.RejectedPacketCount != 0 ||
            _replication.ActiveConnectionCount != Players || _replication.ReplicatedEntityCount != Entities ||
            _replication.PacketsDropped != 0 || _replication.QualityMetrics.ForcedRingLossCount != 0 ||
            Display.EntityCount != Entities || Display.CorrectionsMeasured == 0 ||
            Display.ScopedPlayers is <= 1 or >= Players)
        {
            throw new InvalidOperationException("Arena replication, AoI or reconciliation did not reach steady state.");
        }

        for (int i = 0; i < Players; i++)
        {
            if (_inputs[i].ConsumedCount == 0 || !_clients[i].Ready)
            {
                throw new InvalidOperationException($"Client {i} failed to exchange inputs and snapshots.");
            }
        }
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

    internal sealed class Movement : IPredictedSimulation<Command, NetTransform3D>
    {
        internal readonly NetTransform3DSerializer Codec = new(new(-48, -8, -48), new(48, 8, 48), 16);

        public void Step(in NetTransform3D state, in Command input, float dt, out NetTransform3D next)
        {
            Vector3 v = input.Velocity;
            Vector3 p = state.Position + v * dt;
            if (p.LengthSquared() > 900)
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
    private sealed class Endpoint(UdpNetTransportOptions options, int serverPort, int index, Action<NetTransportEvent>? receive) : INetTransport
    {
        private readonly NetConditioner _inbound = new(new NetConditionerOptions
        {
            LatencyMs = 25, JitterMs = 10, PacketLoss = .02f, Seed = unchecked(9173 + index * 104729)
        }, capacity: serverPort == 0 ? 1024 : 64);
        internal UdpNetTransport Transport { get; } = serverPort == 0
            ? UdpNetTransport.CreateServer(IPAddress.Loopback, port: 0, options)
            : UdpNetTransport.CreateClient(IPAddress.Loopback, serverPort, options);
        internal long SentBytes { get; private set; }
        internal long Sent { get; private set; }
        internal long Received { get; private set; }
        internal long Drops => _inbound.DroppedPacketCount;
        internal Action<NetTick>? BeforeSnapshot;
        public bool IsServer => Transport.IsServer;
        public PacketBufferPool BufferPool => Transport.BufferPool;
        public void Disconnect(NetConnectionId id) => Transport.Disconnect(id);
        public void Dispose()
        {
            _inbound.Dispose();
            Transport.Dispose();
        }

        internal void Advance() => _inbound.Advance(Dt);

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
                _inbound.Enqueue(ev.ConnectionId, ev.Channel, ev.Packet);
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
            return true;
        }

        public bool TryPollEvent(out NetTransportEvent ev)
        {
            while (_inbound.TryDequeueReady(out ev))
            {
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
            return false;
        }
    }

    private sealed class Client : IDisposable
    {
        private readonly EntityWorld _world = new(Entities, WorldSpace.None);
        private readonly ReplicationManager _replication;
        private readonly NetInputBuffer<Command> _history = new();
        private readonly View? _display;
        private NetTick _pending;
        internal readonly Endpoint Link;
        internal bool Ready => Link.Transport.IsConnected && Link.Transport.RejectedPacketCount == 0 &&
            _replication.ActiveConnectionCount == 1 && _replication.PacketsDropped == 0 &&
            _replication.ReplicatedEntityCount is > 0 and < Entities && _replication.PacketsSent > 0 &&
            _world.Registry.ActiveCount == _replication.ReplicatedEntityCount;

        internal Client(UdpNetTransportOptions options, int serverPort, int index, NetComponentRegistry registry, View? display)
        {
            _display = display;
            Link = new Endpoint(options, serverPort, index, display is null ? null : display.Radar);
            if (display is not null)
            {
                Link.BeforeSnapshot = BeginSnapshot;
            }

            _replication = new ReplicationManager(ReplicationRole.Client, registry, Entities, Entities,
                maxConnections: 1, maxPacketsPerTick: 1);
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
            _world.BeginFrame((float)Dt);
            _replication.ProcessTransportEvents(Link, _world);
            _world.EndFrame((float)Dt); // Commit deferred despawns before slots re-enter interest.
            FinishSnapshot();
            _replication.FlushTick(_world, Link, tick);

            NetTick future = tick.Add(InputLead);
            float t = future.Value * (float)Dt;
            Vector3 target = Formation(i, t + .45f);
            Vector3 current = _replication.EntityMap.TryGetEntity(new NetEntityId(i, 1), out var local)
                ? _world.Table<NetTransform3D>().GetRef(local).Position : Formation(i, t);
            Vector3 v = target - current;
            v.Y = 0;
            if (v.LengthSquared() > 1e-6f)
            {
                v = Vector3.Normalize(v);
            }

            uint phase = (future.Value + (uint)i * 17) % 150;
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
                (future.Value + (uint)i * 13) % 60 == 0 || fire && future.Value % 10 == 0);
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
            _world.Dispose();
        }
    }

    internal sealed class View(Movement movement)
    {
        private readonly PredictionController<Command, NetTransform3D> _prediction = new(movement, (float)Dt);
        private readonly InterpolationController _remote = new(Entities, 12, 6, 3);
        private readonly InterpolationController _radar = new(Players, 8, 9, 6);
        private readonly NetTransform3D[] _received = new NetTransform3D[Entities];
        private bool _initialized;
        internal readonly bool[] Scoped = new bool[Entities];
        internal readonly NetTransform3D[] Poses = new NetTransform3D[Entities];
        internal int EntityCount { get; private set; }
        internal int ScopedPlayers { get; private set; }
        internal long CorrectionsMeasured { get; private set; }
        internal double ErrorCm { get; private set; }

        internal void Radar(NetTransportEvent ev)
        {
            var reader = new NetBitReader(ev.Packet.Payload);
            var tick = new NetTick(reader.ReadUInt32());
            EntityCount = reader.ReadUInt16();
            for (int i = 0; i < Players; i++)
            {
                var pos = new Vector3(reader.ReadQuantizedFloat(-Radius, Radius, 10), 0,
                    reader.ReadQuantizedFloat(-Radius, Radius, 10));
                var id = new NetEntityId(i, 1);
                _radar.TrySample(id, tick.Value + 3, out var last, out _);
                var d = pos - last;
                _radar.RecordSnapshot(id, tick, pos, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(d.X, d.Z)));
            }
        }

        internal void Read(NetTick tick, NetEntityMap map, ComponentTable<NetTransform3D> poses, NetInputBuffer<Command> history)
        {
            ScopedPlayers = 0;
            for (int i = 0; i < Entities; i++)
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
                if (i < Players)
                {
                    ScopedPlayers++;
                }

                var pose = poses.GetRef(local);
                if (Scoped[i] && pose == _received[i])
                {
                    continue; // Not included in this delta packet.
                }

                if (i is >= Players and < FirstCrystal &&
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
            _prediction.DecayVisualError((float)Dt);
        }

        internal void Sample(double tick)
        {
            var own = _prediction.CurrentState;
            Poses[0] = new(own.Position + _prediction.VisualPositionError, _prediction.VisualRotationError * own.Rotation);
            for (int i = 1; i < Entities; i++)
            {
                if (!Scoped[i] && i >= Players)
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
