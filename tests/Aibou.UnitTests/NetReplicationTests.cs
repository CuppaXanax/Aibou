using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Memory;
using Aibou.Core.Time;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Wave 1 exit gate tests for <c>Aibou.Networking</c>: bitstream round-trip &amp; quantization accuracy,
/// 1,000,000-packet zero-allocation fuzzing, 1,000-entity dual-host convergence under harsh network impairments,
/// dropped-tick immunity, dedicated-server purity, and steady-state zero-allocation verification.
/// </summary>
[Collection("AllocationGate")]
public sealed class NetReplicationTests
{
    private sealed class TickDriverServices(EntityWorld world, SimulationClock clock) : IAibouServiceProvider
    {
        public T GetRequiredService<T>() where T : class =>
            GetService<T>() ?? throw new InvalidOperationException($"Missing test service {typeof(T).Name}.");

        public T? GetService<T>() where T : class =>
            typeof(T) == typeof(EntityWorld) ? (T)(object)world :
            typeof(T) == typeof(SimulationClock) ? (T)(object)clock : null;

        public IReadOnlyList<T> GetServices<T>() where T : class => Array.Empty<T>();
    }

    private struct ExplodingComponent { }

    private sealed class ExplodingSerializer : INetComponentSerializer<ExplodingComponent>
    {
        public string TypeName => "ExplodingComponent";
        public int FieldCount => 1;
        public void Quantize(in ExplodingComponent source, out ExplodingComponent quantized) => quantized = source;
        public ulong ComputeChangeMask(in ExplodingComponent current, in ExplodingComponent baseline) => 1;
        public void WriteDelta(ref NetBitWriter writer, in ExplodingComponent current, in ExplodingComponent baseline, ulong changeMask) =>
            writer.WriteBool(true);
        public bool TryReadDelta(ref NetBitReader reader, in ExplodingComponent baseline, out ExplodingComponent result) =>
            throw new InvalidOperationException("Test serializer failure.");
    }

    private sealed class FaultableTransport(bool throwAfterDrain = false) : INetTransport
    {
        private readonly Queue<NetTransportEvent> _events = new();
        private bool _threw;

        public PacketBufferPool BufferPool { get; } = new(capacity: 8);
        public bool IsServer => false;

        public void EnqueueData(ReadOnlySpan<byte> payload)
        {
            PacketBuffer packet = BufferPool.Rent();
            payload.CopyTo(packet.BufferSpan);
            _events.Enqueue(new NetTransportEvent(
                NetTransportEventKind.Data,
                new NetConnectionId(1),
                NetChannelKind.Unreliable,
                packet.WithLength(payload.Length)));
        }

        public void EnqueueConnected(uint id = 1) =>
            _events.Enqueue(new NetTransportEvent(
                NetTransportEventKind.Connected,
                new NetConnectionId(id),
                NetChannelKind.Control));

        public bool TryPollEvent(out NetTransportEvent transportEvent)
        {
            if (_events.TryDequeue(out transportEvent))
            {
                return true;
            }

            if (throwAfterDrain && !_threw)
            {
                _threw = true;
                throw new InvalidOperationException("Test poll failure.");
            }

            transportEvent = default;
            return false;
        }

        public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload) => true;
        public void Disconnect(NetConnectionId connectionId) { }

        public void Dispose()
        {
            while (_events.TryDequeue(out NetTransportEvent transportEvent))
            {
                if (transportEvent.Kind == NetTransportEventKind.Data)
                {
                    transportEvent.Packet.Release();
                }
            }
            BufferPool.Dispose();
        }
    }

    private readonly record struct WideComponent(uint A, uint B);

    private sealed class WideSerializer : INetComponentSerializer<WideComponent>
    {
        public string TypeName => nameof(WideComponent);
        public int FieldCount => 2;
        public bool RejectMerge { get; set; }
        public bool OverflowMerge { get; set; }
        public void Quantize(in WideComponent source, out WideComponent quantized) => quantized = source;
        public ulong ComputeChangeMask(in WideComponent current, in WideComponent baseline) =>
            (current.A != baseline.A ? 1UL : 0UL) | (current.B != baseline.B ? 2UL : 0UL);

        public void WriteDelta(ref NetBitWriter writer, in WideComponent current, in WideComponent baseline, ulong changeMask)
        {
            writer.WriteBits(changeMask, FieldCount);
            if ((changeMask & 1) != 0)
            {
                writer.WriteUInt32(current.A);
            }
            if ((changeMask & 2) != 0)
            {
                // Model a 640-byte field; only the local partial merge writes B alone.
                int words = changeMask == 2 && OverflowMerge ? 512 : 160;
                for (int i = 0; i < words; i++)
                {
                    writer.WriteUInt32(current.B);
                }
            }
        }

        public bool TryReadDelta(ref NetBitReader reader, in WideComponent baseline, out WideComponent result)
        {
            result = baseline;
            if (!reader.TryReadBits(FieldCount, out ulong mask) || (mask == 2 && RejectMerge))
            {
                return false;
            }
            uint a = (mask & 1) != 0 ? reader.ReadUInt32() : baseline.A;
            uint b = baseline.B;
            if ((mask & 2) != 0)
            {
                for (int i = 0; i < 160; i++)
                {
                    b = reader.ReadUInt32();
                }
            }
            result = new WideComponent(a, b);
            return !reader.HasError;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Capacity_ReorderedWideDelta_CommitsFieldKeysOnlyAfterMerge(bool rejectMerge, bool overflowMerge)
    {
        var serializer = new WideSerializer();
        var registry = new NetComponentRegistry();
        registry.Register(serializer);
        var client = new ReplicationManager(ReplicationRole.Client, registry, 8, 16, 1);
        using var world = new EntityWorld(maxEntities: 16);
        var netId = new NetEntityId(1, 1);

        byte[] Packet(ushort tick, ulong mask)
        {
            byte[] bytes = new byte[PacketBufferPool.SafePayloadBudget];
            var writer = new NetBitWriter(bytes);
            new NetPacketHeader(registry.ProtocolHash, tick, 0, 0, tick, 1).Write(ref writer);
            writer.WriteBits(tick == 1 ? 1UL : 2UL, 2);
            writer.WriteUInt32(netId.RawValue);
            writer.WriteBits(1, 1);
            writer.WriteBool(true);
            writer.WriteBits(mask, serializer.FieldCount);
            serializer.WriteDelta(ref writer, new WideComponent(tick, tick), default, mask);
            writer.WriteBits(0, 2);
            return bytes.AsSpan(0, writer.Flush()).ToArray();
        }

        Assert.True(client.DecodePacket(Packet(1, 3), world));
        Assert.True(client.DecodePacket(Packet(3, 1), world));
        Assert.True(client.EntityMap.TryGetEntity(netId, out EntityId entity));
        byte[] reordered = Packet(2, 3);
        if (rejectMerge || overflowMerge)
        {
            serializer.RejectMerge = rejectMerge;
            serializer.OverflowMerge = overflowMerge;
            Assert.False(client.DecodePacket(reordered, world));
            Assert.Equal(new WideComponent(3, 1), world.Table<WideComponent>().GetRef(entity));
            serializer.RejectMerge = serializer.OverflowMerge = false;
        }
        Assert.True(client.DecodePacket(reordered, world));
        Assert.Equal(new WideComponent(3, 2), world.Table<WideComponent>().GetRef(entity));
    }

    [Theory]
    [InlineData(17, 17)]
    [InlineData(16, 17)]
    [InlineData(17, 16)]
    public void Capacity_DeferredWrites_HonorConfiguredPacketBudget(int initial, int configured)
    {
        var registry = new NetComponentRegistry();
        registry.Register(new WideSerializer());
        using var scheduler = new JobScheduler(workerCount: 2);
        using var world = new EntityWorld(maxEntities: 32);
        using var transport = new FaultableTransport();
        var server = new ReplicationManager(ReplicationRole.Server, registry, 32, 32, 2, initial)
        {
            JobScheduler = scheduler,
            MaxPacketsPerTick = configured,
        };
        transport.EnqueueConnected(1);
        transport.EnqueueConnected(2);
        server.ProcessTransportEvents(transport, world);
        for (int i = 0; i < 18; i++)
        {
            Entity entity = world.Spawn();
            world.Table<WideComponent>().Set(entity.Id, new WideComponent(1, 1));
            server.Replicate(entity.Id);
        }
        server.FlushTick(world, transport, new NetTick(1));
        Assert.Equal(2L * configured, server.PacketsSent);
        Assert.Throws<ArgumentOutOfRangeException>(() => server.MaxPacketsPerTick = 0);
        Assert.Equal(configured, server.MaxPacketsPerTick);
    }

    private static byte[] CreateExplodingUpdatePacket(uint protocolHash)
    {
        byte[] bytes = new byte[64];
        var writer = new NetBitWriter(bytes);
        new NetPacketHeader(protocolHash, sequence: 1, ack: 0, ackBits: 0, tick: 1, flags: 1).Write(ref writer);
        writer.WriteBits(2, 2);
        writer.WriteUInt32(new NetEntityId(1, 1).RawValue);
        writer.WriteBits(1, 1);
        writer.WriteBool(true);
        writer.WriteBits(1, 1);
        writer.WriteBits(0, 2);
        return bytes.AsSpan(0, writer.Flush()).ToArray();
    }

    [Fact]
    public void Bitstream_RandomWidths1To64_AndVarUInt_RoundTripExactly()
    {
        var rng = new Random(20261213);
        Span<byte> buffer = stackalloc byte[4096];

        const int sampleCount = 256;
        Span<int> widths = stackalloc int[sampleCount];
        Span<ulong> values = stackalloc ulong[sampleCount];
        Span<bool> bools = stackalloc bool[sampleCount];
        Span<uint> varUints = stackalloc uint[64];

        var writer = new NetBitWriter(buffer);
        for (int i = 0; i < sampleCount; i++)
        {
            int w = rng.Next(1, 65);
            ulong raw = ((ulong)(uint)rng.Next() << 32) | (uint)rng.Next();
            ulong mask = w == 64 ? ulong.MaxValue : (1UL << w) - 1UL;
            widths[i] = w;
            values[i] = raw & mask;
            bools[i] = (raw & 1UL) != 0;

            writer.WriteBool(bools[i]);
            writer.WriteBits(values[i], w);
        }

        for (int i = 0; i < varUints.Length; i++)
        {
            varUints[i] = i switch
            {
                0 => 0u,
                1 => 127u,
                2 => 128u,
                3 => 16383u,
                4 => 16384u,
                5 => uint.MaxValue,
                _ => (uint)rng.Next()
            };
            writer.WriteVarUInt(varUints[i]);
        }

        // Verify Mark / Rewind rolls back cleanly.
        NetBitWriterMark mark = writer.Mark();
        writer.WriteUInt32(0xDEAD_BEEFu);
        writer.Rewind(mark);
        writer.WriteUInt32(0xCAFE_BABEu);

        Assert.False(writer.Overflowed);
        int byteCount = writer.Flush();

        var reader = new NetBitReader(buffer.Slice(0, byteCount));
        for (int i = 0; i < sampleCount; i++)
        {
            Assert.True(reader.TryReadBool(out bool b));
            Assert.Equal(bools[i], b);
            Assert.True(reader.TryReadBits(widths[i], out ulong v));
            Assert.Equal(values[i], v);
        }

        for (int i = 0; i < varUints.Length; i++)
        {
            Assert.True(reader.TryReadVarUInt(out uint vu));
            Assert.Equal(varUints[i], vu);
        }

        Assert.True(reader.TryReadUInt32(out uint sentinel));
        Assert.Equal(0xCAFE_BABEu, sentinel);
        Assert.False(reader.HasError);
    }

    [Fact]
    public void Replication_QueuedPacketsMutateWorldOnlyAtCommit_AndResetReleasesQueuedBuffers()
    {
        var registry = new NetComponentRegistry();
        registry.Register<NetTransform3D>(new NetTransform3DSerializer());
        using var serverWorld = new EntityWorld(maxEntities: 16);
        using var clientWorld = new EntityWorld(maxEntities: 16);
        var serverReplication = new ReplicationManager(
            ReplicationRole.Server, registry, maxNetEntities: 8, maxLocalEntities: 16, maxConnections: 1);
        var clientReplication = new ReplicationManager(
            ReplicationRole.Client, registry, maxNetEntities: 8, maxLocalEntities: 16, maxConnections: 1);
        clientReplication.MaxEventsPerCommit = 1;
        clientReplication.PendingCommitCapacity = 2;
        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) =
            InProcessNetTransport.CreatePair(poolCapacity: 32);
        using var _serverTransport = serverTransport;
        using var _clientTransport = clientTransport;

        serverReplication.ProcessTransportEvents(serverTransport, serverWorld);
        Entity entity = serverWorld.Spawn();
        serverWorld.Table<NetTransform3D>().Set(
            entity.Id,
            new NetTransform3D(new Vector3(12f, 3f, -8f), Quaternion.Identity));
        NetEntityId netId = serverReplication.Replicate(entity.Id);
        serverReplication.FlushTick(serverWorld, serverTransport, new NetTick(1));

        Assert.Equal(1, clientReplication.QueueTransportEventsForCommit(clientTransport, clientWorld));
        Assert.Equal(2, clientReplication.PendingCommitCapacity);
        Assert.Equal(1, clientReplication.MaxEventsPerCommit);
        Assert.Equal(0, clientWorld.EntityCount);
        Assert.Equal(0, clientReplication.EntityMap.Count);
        Assert.Equal(1, clientWorld.CommitCommands());
        Assert.Equal(0, clientWorld.EntityCount);
        Assert.Equal(0, clientReplication.PendingCommitEventCount);
        Assert.Equal(1, clientReplication.QueueTransportEventsForCommit(clientTransport, clientWorld));
        Assert.Equal(1, clientWorld.CommitCommands());
        Assert.True(clientReplication.EntityMap.TryGetEntity(netId, out EntityId clientId));
        Assert.Equal(1, clientWorld.EntityCount);
        Assert.True(
            Vector3.Distance(new Vector3(12f, 3f, -8f), clientWorld.Table<NetTransform3D>().GetRef(clientId).Position) < 0.01f);

        clientReplication.FlushTick(clientWorld, clientTransport, new NetTick(1));
        serverReplication.ProcessTransportEvents(serverTransport, serverWorld);
        serverWorld.Table<NetTransform3D>().Set(
            entity.Id,
            new NetTransform3D(new Vector3(20f, 4f, -10f), Quaternion.Identity));
        serverReplication.FlushTick(serverWorld, serverTransport, new NetTick(2));
        Assert.Equal(1, clientReplication.QueueTransportEventsForCommit(clientTransport, clientWorld));
        Assert.Equal(1, clientTransport.BufferPool.InUseCount);
        clientWorld.Reset();
        Assert.Equal(0, clientTransport.BufferPool.InUseCount);
    }

    [Fact]
    public void ReplicationCommitQueue_BoundsBatchesAndRecoversAfterPollEnqueueAndProcessingFailures()
    {
        var registry = new NetComponentRegistry();
        registry.Register<ExplodingComponent>(new ExplodingSerializer());
        var replication = new ReplicationManager(
            ReplicationRole.Client, registry, maxNetEntities: 8, maxLocalEntities: 16, maxConnections: 1)
        {
            MaxEventsPerCommit = 2,
            PendingCommitCapacity = 4,
        };
        using var transport = new FaultableTransport(throwAfterDrain: true);
        using var world = new EntityWorld(maxEntities: 16);

        transport.EnqueueData([0xFF]);
        Assert.Throws<InvalidOperationException>(() => replication.QueueTransportEventsForCommit(transport, world));
        Assert.Equal(1, replication.PendingCommitEventCount);
        Assert.Throws<InvalidOperationException>(() => replication.PendingCommitCapacity = 8);
        Assert.Throws<InvalidOperationException>(() => replication.MaxEventsPerCommit = 1);
        Assert.Equal(1, world.CommitCommands());
        Assert.Equal(0, replication.PendingCommitEventCount);
        Assert.Equal(0, transport.BufferPool.InUseCount);

        transport.EnqueueData(CreateExplodingUpdatePacket(registry.ProtocolHash));
        Assert.Equal(1, replication.QueueTransportEventsForCommit(transport, world));
        Assert.Throws<InvalidOperationException>(() => world.CommitCommands());
        Assert.Equal(0, replication.PendingCommitEventCount);
        Assert.Equal(0, transport.BufferPool.InUseCount);

        using var stoppedWorld = new EntityWorld(maxEntities: 16);
        stoppedWorld.Shutdown();
        transport.EnqueueData([0xFF]);
        Assert.Throws<ObjectDisposedException>(() => replication.QueueTransportEventsForCommit(transport, stoppedWorld));
        Assert.Equal(0, replication.PendingCommitEventCount);
        Assert.Equal(0, transport.BufferPool.InUseCount);

        transport.EnqueueConnected();
        Assert.Equal(1, replication.QueueTransportEventsForCommit(transport, world));
        Assert.Equal(1, world.CommitCommands());
        Assert.Equal(1, replication.ActiveConnectionCount);

        transport.EnqueueConnected();
        transport.EnqueueConnected();
        transport.EnqueueConnected();
        Assert.Equal(2, replication.QueueTransportEventsForCommit(transport, world));
        Assert.Equal(2, replication.PendingCommitEventCount);
        Assert.Equal(0, replication.QueueTransportEventsForCommit(transport, world));
        Assert.Equal(1, world.CommitCommands());
        Assert.Equal(1, replication.QueueTransportEventsForCommit(transport, world));
        Assert.Equal(1, world.CommitCommands());
    }

    [Fact]
    public void PacketSerializationPipeline_CompressesAndDecompressesOptInReplicationTraffic()
    {
        var registry = NetComponentRegistry.CreateDefault();
        using var serverWorld = new EntityWorld(maxEntities: 128);
        using var clientWorld = new EntityWorld(maxEntities: 128);
        var serverReplication = new ReplicationManager(
            ReplicationRole.Server, registry, maxNetEntities: 64, maxLocalEntities: 128, maxConnections: 1);
        var clientReplication = new ReplicationManager(
            ReplicationRole.Client, registry, maxNetEntities: 64, maxLocalEntities: 128, maxConnections: 1);
        var serverPipeline = new NetPacketSerializationPipeline();
        var clientPipeline = new NetPacketSerializationPipeline();
        serverReplication.PacketSerializationPipeline = serverPipeline;
        clientReplication.PacketSerializationPipeline = clientPipeline;
        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) =
            InProcessNetTransport.CreatePair(poolCapacity: 128);
        using var _serverTransport = serverTransport;
        using var _clientTransport = clientTransport;

        serverReplication.ProcessTransportEvents(serverTransport, serverWorld);
        clientReplication.ProcessTransportEvents(clientTransport, clientWorld);
        for (int i = 0; i < 64; i++)
        {
            Entity entity = serverWorld.Spawn();
            serverWorld.Table<NetTransform3D>().Set(
                entity.Id,
                new NetTransform3D(new Vector3(1f, 2f, 3f), Quaternion.Identity));
            serverReplication.Replicate(entity.Id);
        }

        serverReplication.FlushTick(serverWorld, serverTransport, new NetTick(1));
        clientReplication.ProcessTransportEvents(clientTransport, clientWorld);

        Assert.True(serverPipeline.CompressedPackets > 0);
        Assert.Equal(serverPipeline.PacketsSent, serverReplication.PacketsSent);
        Assert.Equal(serverPipeline.WireBytesSent, serverReplication.TotalBytesSent);
        Assert.Equal(64, clientReplication.EntityMap.Count);
        Assert.True(clientPipeline.PacketsReceived > 0);
        Assert.True(clientPipeline.PlainBytesReceived > clientPipeline.WireBytesReceived);
        Assert.Equal(0, clientPipeline.DecompressionFailures);

        clientReplication.FlushTick(clientWorld, clientTransport, new NetTick(2));
        serverReplication.ProcessTransportEvents(serverTransport, serverWorld);
        Assert.Equal(1, clientPipeline.PacketsSent);
        Assert.Equal(0, clientPipeline.CompressedPackets);
        Assert.Equal(1, serverPipeline.PacketsReceived);
        Assert.Equal(clientPipeline.PlainBytesSent, serverPipeline.WireBytesReceived);
        Assert.Equal(0, serverPipeline.DecompressionFailures);
    }

    [Fact]
    public void QuantizedFloat_AndVector3_ErrorAtMostHalfLsb()
    {
        var rng = new Random(424242);
        Span<byte> buffer = stackalloc byte[64];

        int[] bitWidths = [4, 8, 10, 12, 16, 20, 24];
        foreach (int bits in bitWidths)
        {
            const float min = -512.0f;
            const float max = 512.0f;
            double maxInt = (1UL << bits) - 1UL;
            double halfLsb = (max - min) / (2.0 * maxInt) + 1e-5;

            for (int i = 0; i < 2000; i++)
            {
                float input = (float)(min + rng.NextDouble() * (max - min));
                var writer = new NetBitWriter(buffer);
                writer.WriteQuantizedFloat(input, min, max, bits);
                int len = writer.Flush();

                var reader = new NetBitReader(buffer.Slice(0, len));
                Assert.True(reader.TryReadQuantizedFloat(min, max, bits, out float decoded));
                Assert.False(reader.HasError);
                Assert.True(
                    Math.Abs(decoded - input) <= halfLsb,
                    $"Quantization error {Math.Abs(decoded - input)} exceeded half LSB {halfLsb} for {bits} bits.");
            }
        }

        // Vector3 round-trip check.
        var minV = new Vector3(-1000f, -250f, -1000f);
        var maxV = new Vector3(1000f, 250f, 1000f);
        const int vecBits = 20;
        double vecHalfLsbX = (maxV.X - minV.X) / (2.0 * ((1UL << vecBits) - 1UL)) + 1e-4;
        double vecHalfLsbY = (maxV.Y - minV.Y) / (2.0 * ((1UL << vecBits) - 1UL)) + 1e-4;

        for (int i = 0; i < 1000; i++)
        {
            var v = new Vector3(
                (float)(minV.X + rng.NextDouble() * (maxV.X - minV.X)),
                (float)(minV.Y + rng.NextDouble() * (maxV.Y - minV.Y)),
                (float)(minV.Z + rng.NextDouble() * (maxV.Z - minV.Z)));

            var writer = new NetBitWriter(buffer);
            writer.WriteQuantizedVector3(v, minV, maxV, vecBits);
            int len = writer.Flush();

            var reader = new NetBitReader(buffer.Slice(0, len));
            Assert.True(reader.TryReadQuantizedVector3(minV, maxV, vecBits, out Vector3 decoded));
            Assert.True(Math.Abs(decoded.X - v.X) <= vecHalfLsbX);
            Assert.True(Math.Abs(decoded.Y - v.Y) <= vecHalfLsbY);
            Assert.True(Math.Abs(decoded.Z - v.Z) <= vecHalfLsbX);
        }
    }

    [Fact]
    public void SmallestThreeQuaternion_10000RandomUnitQuaternions_WithinErrorBound()
    {
        var rng = new Random(987654);
        Span<byte> buffer = stackalloc byte[8];

        double maxHalfAngleError = 0.0;
        double sumHalfAngleError = 0.0;

        for (int i = 0; i < 10_000; i++)
        {
            // Uniformly distributed random unit quaternion (Shoemake method).
            double u1 = rng.NextDouble();
            double u2 = rng.NextDouble() * 2.0 * Math.PI;
            double u3 = rng.NextDouble() * 2.0 * Math.PI;
            double s1 = Math.Sqrt(1.0 - u1);
            double s2 = Math.Sqrt(u1);

            var q = Quaternion.Normalize(new Quaternion(
                (float)(s1 * Math.Sin(u2)),
                (float)(s1 * Math.Cos(u2)),
                (float)(s2 * Math.Sin(u3)),
                (float)(s2 * Math.Cos(u3))));

            var writer = new NetBitWriter(buffer);
            writer.WriteSmallestThreeQuaternion(q, bitsPerComponent: 10);
            Assert.Equal(32, writer.BitPosition);
            int len = writer.Flush();
            Assert.Equal(4, len);

            var reader = new NetBitReader(buffer.Slice(0, len));
            Assert.True(reader.TryReadSmallestThreeQuaternion(out Quaternion decoded, bitsPerComponent: 10));
            Assert.False(reader.HasError);

            double dot = Math.Abs((double)q.X * decoded.X + (double)q.Y * decoded.Y + (double)q.Z * decoded.Z + (double)q.W * decoded.W);
            dot = Math.Clamp(dot, 0.0, 1.0);
            double halfAngle = Math.Acos(dot);
            sumHalfAngleError += halfAngle;
            if (halfAngle > maxHalfAngleError)
            {
                maxHalfAngleError = halfAngle;
            }
        }

        double meanHalfAngleError = sumHalfAngleError / 10_000.0;
        // 32-bit smallest-three (10 bits/component) has mean quaternion angle ~0.0007 rad and theoretical worst-case < 0.0025 rad.
        Assert.True(meanHalfAngleError < 0.001, $"Mean quaternion reconstruction error {meanHalfAngleError:F6} rad exceeded 0.001 rad.");
        Assert.True(maxHalfAngleError < 0.0025, $"Max quaternion reconstruction error {maxHalfAngleError:F6} rad exceeded 0.0025 rad.");
    }

    [Fact]
    public void Fuzzing_OneMillionRandomPackets_ZeroExceptionsAndZeroAllocations()
    {
        NetComponentRegistry registry = NetComponentRegistry.CreateDefault();
        var decoder = new ReplicationManager(ReplicationRole.Client, registry, maxNetEntities: 256, maxLocalEntities: 1024, maxConnections: 1);
        byte[] packet = new byte[64];

        // Warm up JIT before measuring allocations.
        for (int i = 0; i < 2000; i++)
        {
            var r = new NetBitReader(packet);
            _ = r.TryReadUInt32(out _);
            _ = r.TryReadSmallestThreeQuaternion(out _);
            _ = r.TryReadVarUInt(out _);
            _ = decoder.DecodePacket(packet, world: null);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        ulong rngState = 0x1234_5678_9ABC_DEF0UL;
        uint validHash = registry.ProtocolHash;

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 1_000_000; i++)
        {
            // Fast inline xorshift64* to fill random length 0..64 bytes with 0 B allocation.
            rngState ^= rngState >> 12;
            rngState ^= rngState << 25;
            rngState ^= rngState >> 27;
            ulong v0 = unchecked(rngState * 0x2545_F491_4F6C_DD1DUL);
            int len = (int)(v0 & 63UL);

            for (int b = 0; b < len; b += 8)
            {
                rngState ^= rngState >> 12;
                rngState ^= rngState << 25;
                rngState ^= rngState >> 27;
                ulong chunk = unchecked(rngState * 0x2545_F491_4F6C_DD1DUL);
                int rem = Math.Min(8, len - b);
                for (int k = 0; k < rem; k++)
                {
                    packet[b + k] = (byte)(chunk >> (k * 8));
                }
            }

            // Every 4th packet, forge a valid ProtocolHash so the replication op/component loop is heavily fuzzed too.
            if ((i & 3) == 0 && len >= 4)
            {
                packet[0] = (byte)validHash;
                packet[1] = (byte)(validHash >> 8);
                packet[2] = (byte)(validHash >> 16);
                packet[3] = (byte)(validHash >> 24);
            }

            ReadOnlySpan<byte> span = packet.AsSpan(0, len);

            // Fuzz NetBitReader directly.
            var reader = new NetBitReader(span);
            _ = reader.TryReadBool(out _);
            _ = reader.TryReadBits((int)((v0 >> 8) & 63UL) + 1, out _);
            _ = reader.TryReadVarUInt(out _);
            _ = reader.TryReadQuantizedFloat(-100f, 100f, 16, out _);
            _ = reader.TryReadSmallestThreeQuaternion(out _);

            // Fuzz ReplicationManager packet decoder.
            _ = decoder.DecodePacket(span, world: null);
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void DualHost_1000Entities_Under20PercentLoss100MsJitterAndReordering_ConvergesBitExactly()
    {
        var s2c = new NetConditionerOptions
        {
            PacketLoss = 0.20f,
            LatencyMs = 100.0f,
            JitterMs = 30.0f,
            ReorderChance = 0.25f,
            Seed = 7777
        };
        var c2s = new NetConditionerOptions
        {
            PacketLoss = 0.20f,
            LatencyMs = 100.0f,
            JitterMs = 30.0f,
            ReorderChance = 0.25f,
            Seed = 8888
        };

        var transformSerializer = new NetTransform3DSerializer();
        NetComponentRegistry registry = NetComponentRegistry.CreateDefault(transformSerializer);

        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: 4096),
            registry: registry,
            serverToClientConditioner: s2c,
            clientToServerConditioner: c2s,
            tickRateHz: 60,
            maxNetEntities: 2048,
            maxPacketsPerTick: 16);

        runner.Start();

        const int entityCount = 1000;
        var netIds = new NetEntityId[entityCount];
        var expectedQuantized = new NetTransform3D[entityCount];
        var rng = new Random(13371337);

        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();

        for (int i = 0; i < entityCount; i++)
        {
            Entity entity = runner.ServerWorld.Spawn();
            var raw = new NetTransform3D(
                new Vector3(
                    (float)(rng.NextDouble() * 1000.0 - 500.0),
                    (float)(rng.NextDouble() * 200.0 - 100.0),
                    (float)(rng.NextDouble() * 1000.0 - 500.0)),
                Quaternion.Normalize(new Quaternion(
                    (float)(rng.NextDouble() * 2.0 - 1.0),
                    (float)(rng.NextDouble() * 2.0 - 1.0),
                    (float)(rng.NextDouble() * 2.0 - 1.0),
                    (float)(rng.NextDouble() * 2.0 - 1.0))));

            serverTable.Set(entity.Id, in raw);
            netIds[i] = runner.ServerReplication.Replicate(entity.Id);
            transformSerializer.Quantize(in raw, out expectedQuantized[i]);
        }

        // Run initial ticks, then mutate half the entities to test delta convergence under harsh loss & reordering.
        runner.RunFrames(60, 1.0 / 60.0);

        for (int i = 0; i < entityCount; i += 2)
        {
            Assert.True(runner.ServerReplication.EntityMap.TryGetEntity(netIds[i], out EntityId serverEntity));
            var updated = new NetTransform3D(
                new Vector3(
                    (float)(rng.NextDouble() * 1000.0 - 500.0),
                    (float)(rng.NextDouble() * 200.0 - 100.0),
                    (float)(rng.NextDouble() * 1000.0 - 500.0)),
                Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(
                    (float)(rng.NextDouble() * Math.PI * 2.0),
                    (float)(rng.NextDouble() * Math.PI - Math.PI * 0.5),
                    (float)(rng.NextDouble() * Math.PI))));

            serverTable.Set(serverEntity, in updated);
            transformSerializer.Quantize(in updated, out expectedQuantized[i]);
        }

        // Allow time for loss recovery & ack convergence (~5 seconds simulated at 60 Hz).
        runner.RunFrames(300, 1.0 / 60.0);

        Assert.True(runner.ClientTransport.InboundConditioner!.DroppedPacketCount > 0, "Expected conditioner to drop packets during test.");
        Assert.Equal(entityCount, runner.ClientReplication.ReplicatedEntityCount);

        ComponentTable<NetTransform3D> clientTable = runner.ClientWorld.Table<NetTransform3D>();
        for (int i = 0; i < entityCount; i++)
        {
            Assert.True(
                runner.ClientReplication.EntityMap.TryGetEntity(netIds[i], out EntityId clientEntity),
                $"Entity {i} ({netIds[i]}) was not replicated to client.");
            Assert.True(clientTable.Has(clientEntity), $"Client entity {i} is missing NetTransform3D.");
            NetTransform3D actual = clientTable.GetRef(clientEntity);
            Assert.True(
                expectedQuantized[i].Equals(actual),
                $"Entity {i} ({netIds[i]}) mismatch. Expected Pos={expectedQuantized[i].Position} Rot={expectedQuantized[i].Rotation}, Actual Pos={actual.Position} Rot={actual.Rotation}");
        }

        // Verify reliable despawn convergence under the same harsh network.
        for (int i = 0; i < 50; i++)
        {
            Assert.True(runner.ServerReplication.EntityMap.TryGetEntity(netIds[i], out EntityId serverEntity));
            runner.ServerReplication.StopReplicating(serverEntity);
            runner.ServerWorld.Despawn(serverEntity);
        }

        runner.RunFrames(180, 1.0 / 60.0);

        Assert.Equal(entityCount - 50, runner.ClientReplication.ReplicatedEntityCount);
        for (int i = 0; i < 50; i++)
        {
            Assert.False(runner.ClientReplication.EntityMap.TryGetEntity(netIds[i], out _));
        }
    }

    [Fact]
    public void NetTickDriver_500MsHitch_CatchesUpAllWallTicksWithoutSilentDrop()
    {
        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) = InProcessNetTransport.CreatePair();
        using var _s = serverTransport;
        using var _c = clientTransport;

        using IAibouHost server = AibouHostBuilder.Create()
            .AddWorld(maxEntities: 256)
            .AddNetServer(o =>
            {
                o.Transport = serverTransport;
                o.TickRateHz = 60;
                o.MaxCatchUpTicksPerFrame = 64;
            })
            .Build();

        server.Start();
        NetTickDriver driver = server.Services.GetRequiredService<NetTickDriver>();
        SimulationClock clock = server.Services.GetRequiredService<SimulationClock>();

        Assert.True(clock.IsFixedStepDriver(driver));

        // Simulate a 500 ms hitch in a single host frame (30 ticks at 60 Hz).
        server.Tick(0.5);

        Assert.Equal(30u, driver.CurrentTick.Value);
        Assert.Equal(30L, driver.TotalFixedSteps);
        Assert.Equal(30UL, clock.FixedStepIndex);
        Assert.InRange(clock.FixedInterpolationAlpha, 0f, 1f);
    }

    [Fact]
    public void NetTickDriver_ClockClaimConflictsLeaveWinningTimingAndRejectedDriversUnbound()
    {
        using var world = new EntityWorld(maxEntities: 16);
        var clock = new SimulationClock { FixedDeltaTime = 0.05f };
        var services = new TickDriverServices(world, clock);

        (InProcessNetTransport winningTransport, InProcessNetTransport winningClient) =
            InProcessNetTransport.CreatePair();
        using var _winningTransport = winningTransport;
        using var _winningClient = winningClient;
        using var winner = new NetTickDriver(
            ReplicationRole.Server,
            winningTransport,
            new ReplicationManager(ReplicationRole.Server, NetComponentRegistry.CreateDefault(), maxNetEntities: 8, maxLocalEntities: 16, maxConnections: 1),
            tickRateHz: 40);
        winner.Initialize(services);
        float winningStep = clock.FixedDeltaTime;

        using var rejectedInitialize = new NetTickDriver(
            ReplicationRole.Server,
            winningTransport,
            new ReplicationManager(ReplicationRole.Server, NetComponentRegistry.CreateDefault(), maxNetEntities: 8, maxLocalEntities: 16, maxConnections: 1),
            tickRateHz: 120);
        Assert.Throws<InvalidOperationException>(() => rejectedInitialize.Initialize(services));
        Assert.Equal(winningStep, clock.FixedDeltaTime);
        Assert.True(clock.IsFixedStepDriver(winner));
        using var initializeArena = new LinearArena(1024);
        rejectedInitialize.Tick(new FrameContext(initializeArena));
        Assert.Equal(0, rejectedInitialize.Replication.ActiveConnectionCount);

        (InProcessNetTransport standaloneTransport, InProcessNetTransport standaloneClient) =
            InProcessNetTransport.CreatePair();
        using var _standaloneTransport = standaloneTransport;
        using var _standaloneClient = standaloneClient;
        using var rejectedStandalone = new NetTickDriver(
            ReplicationRole.Server,
            standaloneTransport,
            new ReplicationManager(ReplicationRole.Server, NetComponentRegistry.CreateDefault(), maxNetEntities: 8, maxLocalEntities: 16, maxConnections: 1),
            tickRateHz: 120);
        Assert.Throws<InvalidOperationException>(() =>
            rejectedStandalone.StepStandaloneFrame(world, clock, deltaTimeSeconds: 0.1));
        Assert.Equal(winningStep, clock.FixedDeltaTime);
        Assert.True(clock.IsFixedStepDriver(winner));
        using var standaloneArena = new LinearArena(1024);
        rejectedStandalone.Tick(new FrameContext(standaloneArena));
        Assert.Equal(0, rejectedStandalone.Replication.ActiveConnectionCount);

        winner.StepStandaloneFrame(world, clock, deltaTimeSeconds: winningStep);
        Assert.Equal(1u, winner.CurrentTick.Value);
        Assert.Equal(winningStep, clock.FixedDeltaTime);
    }

    [Fact]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The test intentionally verifies the compiled networking assembly dependency metadata.")]
    public void DedicatedServerHost_LoadsZeroRenderingOrPlatformAssemblies()
    {
        string[] netRefs = typeof(ReplicationManager).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain("Aibou.Rendering", netRefs);
        Assert.DoesNotContain("Aibou.RHI", netRefs);
        Assert.DoesNotContain("Aibou.Platform", netRefs);
        Assert.DoesNotContain("Aibou.Platform.Windows", netRefs);
        Assert.DoesNotContain("Aibou.Platform.Web", netRefs);

        (InProcessNetTransport serverTransport, InProcessNetTransport clientTransport) = InProcessNetTransport.CreatePair();
        using var _s = serverTransport;
        using var _c = clientTransport;

        using IAibouHost dedicatedServer = AibouHostBuilder.Create()
            .AddWorld(maxEntities: 256)
            .AddNetServer(o => o.Transport = serverTransport)
            .Build();

        dedicatedServer.Start();
        EntityWorld world = dedicatedServer.Services.GetRequiredService<EntityWorld>();
        ReplicationManager rep = dedicatedServer.Services.GetRequiredService<ReplicationManager>();

        Entity e = world.Spawn();
        world.Table<NetTransform3D>().Set(e.Id, new NetTransform3D(new Vector3(1f, 2f, 3f), Quaternion.Identity));
        NetEntityId netId = rep.Replicate(e.Id);
        Assert.True(netId.IsValid);

        dedicatedServer.RunFrames(10, 1.0 / 60.0);
        Assert.Equal(10UL, dedicatedServer.Services.GetRequiredService<SimulationClock>().FixedStepIndex);
    }

    [Fact]
    public void DualHost_SteadyState1000Frames_ZeroManagedAllocations()
    {
        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: 1024),
            tickRateHz: 60,
            maxNetEntities: 512,
            maxPacketsPerTick: 8);

        runner.Start();

        const int activeEntities = 64;
        var entities = new EntityId[activeEntities];
        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();

        for (int i = 0; i < activeEntities; i++)
        {
            Entity e = runner.ServerWorld.Spawn();
            entities[i] = e.Id;
            serverTable.Set(e.Id, new NetTransform3D(new Vector3(i * 2f, 0f, 0f), Quaternion.Identity));
            runner.ServerReplication.Replicate(e.Id);
        }

        // Let initial spawns replicate and settle.
        runner.RunFrames(30, 1.0 / 60.0);

        int stepCounter = 0;
        AllocationGate.AssertZeroAllocation(() =>
        {
            stepCounter++;
            // Continuously move 8 entities every frame so steady-state exercises full poll -> quantize -> delta -> send -> recv -> apply -> ack!
            for (int i = 0; i < 8; i++)
            {
                ref NetTransform3D t = ref serverTable.GetRef(entities[i]);
                t.Position = new Vector3((stepCounter % 200) * 0.5f + i, 1.0f, -i);
            }

            runner.Tick(1.0 / 60.0);
        }, warmupFrames: 120, measuredFrames: 1000);
    }

    [Fact]
    public void SpscRing_BasicWaitFreeRoundTrip_AndFullEmptyBounds()
    {
        var ring = new SpscRing<int>(8);
        Assert.True(ring.IsEmpty);
        Assert.Equal(8, ring.Capacity);

        for (int i = 0; i < 8; i++)
        {
            Assert.True(ring.TryEnqueue(i));
        }

        Assert.False(ring.TryEnqueue(99));
        Assert.Equal(8, ring.Count);

        for (int i = 0; i < 8; i++)
        {
            Assert.True(ring.TryDequeue(out int val));
            Assert.Equal(i, val);
        }

        Assert.True(ring.IsEmpty);
        Assert.False(ring.TryDequeue(out _));
    }

    [Fact]
    public void AuditB1B2_AlternatingPositionAndRotationUnderLossAndReorder_ConvergesBitExactly()
    {
        var s2c = new NetConditionerOptions
        {
            PacketLoss = 0.20f,
            LatencyMs = 60.0f,
            JitterMs = 25.0f,
            ReorderChance = 0.35f,
            Seed = 10101
        };
        var c2s = new NetConditionerOptions
        {
            PacketLoss = 0.20f,
            LatencyMs = 60.0f,
            JitterMs = 25.0f,
            ReorderChance = 0.35f,
            Seed = 20202
        };

        var serializer = new NetTransform3DSerializer();
        NetComponentRegistry registry = NetComponentRegistry.CreateDefault(serializer);

        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: 512),
            registry: registry,
            serverToClientConditioner: s2c,
            clientToServerConditioner: c2s,
            tickRateHz: 60,
            maxNetEntities: 256,
            maxPacketsPerTick: 16);

        runner.Start();

        const int count = 64;
        var entities = new EntityId[count];
        var netIds = new NetEntityId[count];
        var expected = new NetTransform3D[count];
        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();

        for (int i = 0; i < count; i++)
        {
            Entity e = runner.ServerWorld.Spawn();
            entities[i] = e.Id;
            var initial = new NetTransform3D(new Vector3(i * 3.0f, 1.0f, -i * 2.0f), Quaternion.Identity);
            serverTable.Set(e.Id, in initial);
            netIds[i] = runner.ServerReplication.Replicate(e.Id);
            serializer.Quantize(in initial, out expected[i]);
        }

        // Settle initial creates.
        runner.RunFrames(60, 1.0 / 60.0);

        // Alternate position-only (even ticks) and rotation-only (odd ticks) changes under 20% loss + 35% reorder.
        for (int t = 0; t < 120; t++)
        {
            for (int i = 0; i < count; i++)
            {
                ref NetTransform3D cur = ref serverTable.GetRef(entities[i]);
                if ((t & 1) == 0)
                {
                    cur.Position = new Vector3(
                        (i * 3.0f) + t * 0.75f,
                        1.0f + (t % 17) * 0.5f,
                        -(i * 2.0f) - t * 0.5f);
                }
                else
                {
                    float yaw = (t * 0.09f + i * 0.13f) % (MathF.PI * 2f);
                    float pitch = MathF.Sin(t * 0.05f + i) * 0.7f;
                    cur.Rotation = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(yaw, pitch, 0.25f));
                }

                serializer.Quantize(in cur, out expected[i]);
            }

            runner.Tick(1.0 / 60.0);
        }

        // Go quiet and allow loss recovery & ack convergence.
        runner.RunFrames(300, 1.0 / 60.0);

        Assert.True(runner.ClientTransport.InboundConditioner!.DroppedPacketCount > 0);
        Assert.Equal(count, runner.ClientReplication.ReplicatedEntityCount);

        ComponentTable<NetTransform3D> clientTable = runner.ClientWorld.Table<NetTransform3D>();
        for (int i = 0; i < count; i++)
        {
            Assert.True(runner.ClientReplication.EntityMap.TryGetEntity(netIds[i], out EntityId clientEntity));
            Assert.True(clientTable.Has(clientEntity));
            NetTransform3D actual = clientTable.GetRef(clientEntity);
            Assert.True(
                expected[i].Equals(actual),
                $"B1/B2 mismatch for entity {i}: expected Pos={expected[i].Position} Rot={expected[i].Rotation}, actual Pos={actual.Position} Rot={actual.Rotation}");
        }
    }

    [Fact]
    public void AuditB4_SameSlotDespawnRespawnEveryTickFor600Ticks_ZeroLeaksAndZeroGhosts()
    {
        const int worldCapacity = 8;
        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: worldCapacity),
            tickRateHz: 60,
            maxNetEntities: 64,
            maxPacketsPerTick: 16);

        runner.Start();

        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();
        Entity current = runner.ServerWorld.Spawn();
        int pinnedSlot = current.Id.SlotIndex;

        // Occupy all remaining server ECS slots with non-replicated entities so Despawn+Spawn ALWAYS reuses pinnedSlot.
        for (int s = 1; s < worldCapacity; s++)
        {
            _ = runner.ServerWorld.Spawn();
        }

        serverTable.Set(current.Id, new NetTransform3D(new Vector3(1f, 2f, 3f), Quaternion.Identity));
        runner.ServerReplication.Replicate(current.Id);
        runner.Tick(1.0 / 60.0);

        for (int t = 1; t <= 600; t++)
        {
            // Despawn without calling StopReplicating; Tick flushes the despawn back onto the top of the LIFO freelist,
            // then Spawn immediately reuses the EXACT same ECS slot with a bumped generation!
            runner.ServerWorld.Despawn(current.Id);
            runner.Tick(1.0 / 60.0);

            current = runner.ServerWorld.Spawn();
            Assert.Equal(pinnedSlot, current.Id.SlotIndex);

            serverTable.Set(current.Id, new NetTransform3D(new Vector3(t * 0.5f, 2f, -t * 0.25f), Quaternion.Identity));
            runner.ServerReplication.Replicate(current.Id);
        }

        // Tick once to replicate the final spawned entity, then allow all destroys and creates to settle.
        runner.RunFrames(60, 1.0 / 60.0);

        // Exactly 1 live replicated entity on server and client, 0 leaked net slots, 0 client ghosts.
        Assert.Equal(worldCapacity, runner.ServerWorld.EntityCount);
        Assert.Equal(1, runner.ServerReplication.ReplicatedEntityCount);
        Assert.Equal(1, runner.ClientReplication.ReplicatedEntityCount);
        Assert.Equal(1, runner.ClientWorld.EntityCount);
    }

    [Fact]
    public void AuditB3_StopReplicatingSameTickAsReplicateUnderReordering_ZeroClientGhosts()
    {
        var s2c = new NetConditionerOptions
        {
            PacketLoss = 0.20f,
            LatencyMs = 50.0f,
            JitterMs = 30.0f,
            ReorderChance = 0.50f,
            Seed = 30303
        };
        var c2s = new NetConditionerOptions
        {
            PacketLoss = 0.20f,
            LatencyMs = 50.0f,
            JitterMs = 30.0f,
            ReorderChance = 0.50f,
            Seed = 40404
        };

        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: 512),
            serverToClientConditioner: s2c,
            clientToServerConditioner: c2s,
            tickRateHz: 60,
            maxNetEntities: 256,
            maxPacketsPerTick: 16);

        runner.Start();
        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();

        // Phase A: Replicate and StopReplicating in the exact same tick (before FlushTick).
        for (int i = 0; i < 50; i++)
        {
            Entity e = runner.ServerWorld.Spawn();
            serverTable.Set(e.Id, new NetTransform3D(new Vector3(i, 0f, 0f), Quaternion.Identity));
            _ = runner.ServerReplication.Replicate(e.Id);
            runner.ServerReplication.StopReplicating(e.Id);
            runner.ServerWorld.Despawn(e.Id);
            runner.Tick(1.0 / 60.0);
        }

        // Phase B: Replicate -> FlushTick (OpCreate in flight) -> StopReplicating immediately while OpCreate is in flight under 50% reordering.
        for (int i = 0; i < 50; i++)
        {
            Entity e = runner.ServerWorld.Spawn();
            serverTable.Set(e.Id, new NetTransform3D(new Vector3(i * 2f, 1f, 0f), Quaternion.Identity));
            _ = runner.ServerReplication.Replicate(e.Id);
            runner.Tick(1.0 / 60.0);
            runner.ServerReplication.StopReplicating(e.Id);
            runner.ServerWorld.Despawn(e.Id);
            runner.Tick(1.0 / 60.0);
        }

        // Settle all in-flight creates, timeouts, and destroys.
        runner.RunFrames(300, 1.0 / 60.0);

        Assert.Equal(0, runner.ServerReplication.ReplicatedEntityCount);
        Assert.Equal(0, runner.ClientReplication.ReplicatedEntityCount);
        Assert.Equal(0, runner.ClientWorld.EntityCount);
    }

    [Fact]
    public void AuditB5_3000MovingEntitiesUnder30PercentPacketLoss_ConvergesBitExactly()
    {
        var s2c = new NetConditionerOptions
        {
            PacketLoss = 0.30f,
            LatencyMs = 40.0f,
            JitterMs = 15.0f,
            ReorderChance = 0.20f,
            Seed = 50505
        };
        var c2s = new NetConditionerOptions
        {
            PacketLoss = 0.30f,
            LatencyMs = 40.0f,
            JitterMs = 15.0f,
            ReorderChance = 0.20f,
            Seed = 60606
        };

        var serializer = new NetTransform3DSerializer();
        NetComponentRegistry registry = NetComponentRegistry.CreateDefault(serializer);

        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: 8192),
            registry: registry,
            serverToClientConditioner: s2c,
            clientToServerConditioner: c2s,
            tickRateHz: 60,
            maxNetEntities: 4096,
            maxPacketsPerTick: 32);

        runner.Start();

        const int entityCount = 3000;
        var entities = new EntityId[entityCount];
        var netIds = new NetEntityId[entityCount];
        var expected = new NetTransform3D[entityCount];
        var rng = new Random(70707);
        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();

        for (int i = 0; i < entityCount; i++)
        {
            Entity e = runner.ServerWorld.Spawn();
            entities[i] = e.Id;
            var raw = new NetTransform3D(
                new Vector3((i % 100) * 5f - 250f, (i / 100) * 3f, 0f),
                Quaternion.Identity);
            serverTable.Set(e.Id, in raw);
            netIds[i] = runner.ServerReplication.Replicate(e.Id);
            serializer.Quantize(in raw, out expected[i]);
        }

        // Move all 3,000 entities continuously for 40 ticks under 30% loss to stress the sent-record ring and refcounted in-flight tracking.
        for (int t = 0; t < 40; t++)
        {
            for (int i = 0; i < entityCount; i++)
            {
                var updated = new NetTransform3D(
                    new Vector3(
                        (i % 100) * 5f - 250f + t * 0.5f,
                        (i / 100) * 3f + (t & 7) * 0.25f,
                        (float)(rng.NextDouble() * 40.0 - 20.0)),
                    Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(
                        (t * 0.07f + i * 0.01f) % (MathF.PI * 2f),
                        0.1f,
                        0f)));
                serverTable.Set(entities[i], in updated);
                if (t == 39)
                {
                    serializer.Quantize(in updated, out expected[i]);
                }
            }

            runner.Tick(1.0 / 60.0);
        }

        // Allow full convergence after movement stops.
        runner.RunFrames(480, 1.0 / 60.0);

        Assert.True(runner.ClientTransport.InboundConditioner!.DroppedPacketCount > 0);
        Assert.Equal(entityCount, runner.ClientReplication.ReplicatedEntityCount);

        ComponentTable<NetTransform3D> clientTable = runner.ClientWorld.Table<NetTransform3D>();
        for (int i = 0; i < entityCount; i++)
        {
            Assert.True(
                runner.ClientReplication.EntityMap.TryGetEntity(netIds[i], out EntityId clientEntity),
                $"Entity {i} missing on client.");
            Assert.True(clientTable.Has(clientEntity));
            NetTransform3D actual = clientTable.GetRef(clientEntity);
            Assert.True(
                expected[i].Equals(actual),
                $"B5 mismatch at entity {i}: expected Pos={expected[i].Position} Rot={expected[i].Rotation}, actual Pos={actual.Position} Rot={actual.Rotation}");
        }
    }

    [Fact]
    public void AuditB2_EntityIdleForOver40000Packets_AppliesNextUpdateAfter16BitSequenceWrap()
    {
        var serializer = new NetTransform3DSerializer();
        NetComponentRegistry registry = NetComponentRegistry.CreateDefault(serializer);

        using DualHostRunner runner = DualHostRunner.Create(
            configureShared: b => b.AddWorld(maxEntities: 256),
            registry: registry,
            tickRateHz: 60,
            maxNetEntities: 64,
            maxPacketsPerTick: 8);

        runner.Start();

        ComponentTable<NetTransform3D> serverTable = runner.ServerWorld.Table<NetTransform3D>();

        Entity idleEntity = runner.ServerWorld.Spawn();
        var initialIdle = new NetTransform3D(new Vector3(10f, 20f, 30f), Quaternion.Identity);
        serverTable.Set(idleEntity.Id, in initialIdle);
        NetEntityId idleNetId = runner.ServerReplication.Replicate(idleEntity.Id);

        Entity chatterEntity = runner.ServerWorld.Spawn();
        serverTable.Set(chatterEntity.Id, new NetTransform3D(Vector3.Zero, Quaternion.Identity));
        _ = runner.ServerReplication.Replicate(chatterEntity.Id);

        // Settle initial spawn.
        runner.RunFrames(10, 1.0 / 60.0);

        // Advance server sequence by > 40,000 packets while idleEntity remains completely untouched.
        // 40,500 puts (newSeq - oldSeq) in the negative half of signed 16-bit sequence space!
        const int chatterTicks = 40_500;
        for (int t = 1; t <= chatterTicks; t++)
        {
            ref NetTransform3D c = ref serverTable.GetRef(chatterEntity.Id);
            c.Position = new Vector3((t % 1000) * 0.5f, 0f, 0f);
            runner.Tick(1.0 / 60.0);
        }

        Assert.True(runner.ServerReplication.PacketsSent > 40_000);

        // Now update the idle entity once and verify the client receives and applies it cleanly.
        var finalIdle = new NetTransform3D(
            new Vector3(-123.5f, 45.25f, 678.75f),
            Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(1.2f, -0.4f, 0.3f)));
        serverTable.Set(idleEntity.Id, in finalIdle);
        serializer.Quantize(in finalIdle, out NetTransform3D expectedIdle);

        runner.RunFrames(10, 1.0 / 60.0);

        ComponentTable<NetTransform3D> clientTable = runner.ClientWorld.Table<NetTransform3D>();
        Assert.True(runner.ClientReplication.EntityMap.TryGetEntity(idleNetId, out EntityId clientIdle));
        NetTransform3D actualIdle = clientTable.GetRef(clientIdle);
        Assert.True(
            expectedIdle.Equals(actualIdle),
            $"B2 16-bit wrap failure: expected Pos={expectedIdle.Position} Rot={expectedIdle.Rotation}, actual Pos={actualIdle.Position} Rot={actualIdle.Rotation}");
    }

    [Fact]
    public void AuditN5N6_PacketBufferGenerationGuard_AndConditionerOrderPreservation()
    {
        // N5: Double-release after slot reuse must not corrupt the new owner's buffer.
        using var pool = new PacketBufferPool(capacity: 1, bufferSize: 64);
        PacketBuffer first = pool.Rent();
        first.Release();

        PacketBuffer second = pool.Rent();
        Assert.Equal(first.SlotIndex, second.SlotIndex);
        Assert.Equal(1, pool.InUseCount);

        // Stale double-release of 'first' must be ignored!
        first.Release();
        Assert.Equal(1, pool.InUseCount);
        Assert.False(pool.TryRent(out _));

        second.Release();
        Assert.Equal(0, pool.InUseCount);

        // N6: ReorderChance == 0 strictly preserves packet delivery order even with jitter.
        using var condPool = new PacketBufferPool(capacity: 64, bufferSize: 16);
        using var conditioner = new NetConditioner(new NetConditionerOptions
        {
            PacketLoss = 0f,
            LatencyMs = 20f,
            JitterMs = 10f,
            ReorderChance = 0f,
            Seed = 999
        });

        for (int i = 0; i < 32; i++)
        {
            PacketBuffer buf = condPool.Rent();
            buf.BufferSpan[0] = (byte)i;
            conditioner.Enqueue(new NetConnectionId(1), NetChannelKind.Unreliable, buf.WithLength(1));
        }

        conditioner.Advance(1.0);
        for (int i = 0; i < 32; i++)
        {
            Assert.True(conditioner.TryDequeueReady(out NetTransportEvent ev));
            Assert.Equal((byte)i, ev.Packet.Payload[0]);
            ev.Packet.Release();
        }
    }
}
