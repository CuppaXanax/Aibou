using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Core.Time;
using Aibou.Networking;
using Aibou.Networking.Physics;
using Aibou.Physics;
using Aibou.Rendering;
using Aibou.World;
using Aibou.World.Components;
using Aibou.World.Networking;
using Aibou.World.Systems;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Wave 2 exit gate tests for competitive FPS prediction/reconciliation, redundant input packing,
/// NTP-style time sync, remote interpolation, server-side lag compensation, real loopback UDP transport,
/// <see cref="RenderPoseOffset"/> + <c>Aibou.Networking.Physics</c>, and 0 B steady-state allocations.
/// </summary>
[Collection("AllocationGate")]
public sealed class NetPredictionAndPhysicsTests
{
    private const float FixedDt = 1f / 60f;
    private const int TickRateHz = 60;

    private struct FpsInput : INetInputCommand<FpsInput>, IEquatable<FpsInput>
    {
        public sbyte MoveX;
        public sbyte MoveZ;
        public byte Buttons;

        public static void Write(ref NetBitWriter writer, in FpsInput command)
        {
            writer.WriteByte(unchecked((byte)command.MoveX));
            writer.WriteByte(unchecked((byte)command.MoveZ));
            writer.WriteByte(command.Buttons);
        }

        public static bool TryRead(ref NetBitReader reader, out FpsInput command)
        {
            if (!reader.TryReadByte(out byte mx) ||
                !reader.TryReadByte(out byte mz) ||
                !reader.TryReadByte(out byte buttons))
            {
                command = default;
                return false;
            }

            command = new FpsInput
            {
                MoveX = unchecked((sbyte)mx),
                MoveZ = unchecked((sbyte)mz),
                Buttons = buttons
            };
            return true;
        }

        public bool Equals(FpsInput other) =>
            MoveX == other.MoveX && MoveZ == other.MoveZ && Buttons == other.Buttons;

        public override bool Equals(object? obj) => obj is FpsInput other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(MoveX, MoveZ, Buttons);
    }

    private struct FpsState
    {
        public Vector3 Position;
        public Vector3 Velocity;
        public Quaternion Rotation;
    }

    private sealed class FpsMovementSimulation : IPredictedSimulation<FpsInput, FpsState>
    {
        private static readonly Vector3 PosMin = new(-512f, -64f, -512f);
        private static readonly Vector3 PosMax = new(512f, 256f, 512f);
        private static readonly Vector3 VelMin = new(-64f, -64f, -64f);
        private static readonly Vector3 VelMax = new(64f, 64f, 64f);

        public void Step(in FpsState currentState, in FpsInput input, float fixedDeltaTime, out FpsState nextState)
        {
            const float speed = 6.0f;
            const float gravity = -18.0f;
            const float jumpSpeed = 7.0f;

            float vx = (input.MoveX / 127f) * speed;
            float vz = (input.MoveZ / 127f) * speed;
            float vy = currentState.Velocity.Y + gravity * fixedDeltaTime;

            bool grounded = currentState.Position.Y <= 0.0001f && vy <= 0f;
            if (grounded && (input.Buttons & 1) != 0)
            {
                vy = jumpSpeed;
            }

            Vector3 pos = currentState.Position + new Vector3(vx, vy, vz) * fixedDeltaTime;
            if (pos.Y < 0f)
            {
                pos.Y = 0f;
                vy = 0f;
            }

            Quaternion rot = Quaternion.Identity;
            if (vx * vx + vz * vz > 0.01f)
            {
                float yaw = MathF.Atan2(vx, vz);
                rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            }

            nextState = new FpsState
            {
                Position = pos,
                Velocity = new Vector3(vx, vy, vz),
                Rotation = rot
            };
        }

        public void QuantizeState(in FpsState state, out FpsState quantized)
        {
            Span<byte> buf = stackalloc byte[32];
            var writer = new NetBitWriter(buf);
            writer.WriteQuantizedVector3(in state.Position, in PosMin, in PosMax, 18);
            writer.WriteQuantizedVector3(in state.Velocity, in VelMin, in VelMax, 14);
            writer.WriteSmallestThreeQuaternion(in state.Rotation, 10);
            int len = writer.Flush();

            var reader = new NetBitReader(buf.Slice(0, len));
            quantized = new FpsState
            {
                Position = reader.ReadQuantizedVector3(in PosMin, in PosMax, 18),
                Velocity = reader.ReadQuantizedVector3(in VelMin, in VelMax, 14),
                Rotation = reader.ReadSmallestThreeQuaternion(10)
            };
        }

        public bool AreStatesWithinTolerance(
            in FpsState predicted,
            in FpsState authoritative,
            out Vector3 positionError,
            out Quaternion rotationError)
        {
            positionError = predicted.Position - authoritative.Position;
            rotationError = Quaternion.Normalize(predicted.Rotation * Quaternion.Inverse(authoritative.Rotation));
            float velErrSq = Vector3.DistanceSquared(predicted.Velocity, authoritative.Velocity);
            return positionError.LengthSquared() <= 0.015f * 0.015f && velErrSq <= 0.05f * 0.05f;
        }
    }

    private static FpsInput ScriptedInput(uint tick)
    {
        int phase = (int)((tick / 45u) % 4u);
        sbyte mx = phase switch { 0 => (sbyte)127, 1 => (sbyte)0, 2 => (sbyte)-127, _ => (sbyte)64 };
        sbyte mz = phase switch { 0 => (sbyte)64, 1 => (sbyte)127, 2 => (sbyte)-64, _ => (sbyte)-127 };
        byte buttons = (tick % 90u == 10u) ? (byte)1 : (byte)0;
        return new FpsInput { MoveX = mx, MoveZ = mz, Buttons = buttons };
    }

    private sealed class DelayedPacket
    {
        public double DeliverAt;
        public byte[] Bytes = Array.Empty<byte>();
        public NetTick ServerTick;
        public FpsState Snapshot;
    }

    [Fact]
    public void FpsDeterminism_ZeroLoss_80msRtt_600Ticks_ZeroReconciliations()
    {
        var sim = new FpsMovementSimulation();
        var clientPrediction = new PredictionController<FpsInput, FpsState>(sim, FixedDt, capacity: 128);
        var clientInputs = new NetInputBuffer<FpsInput>(capacity: 128);
        var serverInputs = new NetInputBuffer<FpsInput>(capacity: 128);
        var timeSync = new NetTimeSync(targetLeadTicks: 2, maxDilation: 0.05f);

        var initial = new FpsState
        {
            Position = new Vector3(0f, 0f, 0f),
            Velocity = Vector3.Zero,
            Rotation = Quaternion.Identity
        };

        clientPrediction.Initialize(new NetTick(0u), in initial);
        FpsState serverState = initial;

        const double oneWaySeconds = 0.040; // 80 ms RTT
        const uint leadTicks = 5u; // ~40 ms one-way (~2.4 ticks) + 2 lead ticks
        var toServer = new List<DelayedPacket>();
        var toClient = new List<DelayedPacket>();
        Span<byte> wire = stackalloc byte[256];

        // Pre-seed initial lead inputs so the server has tick 1..leadTicks in flight on time.
        for (uint t = 1u; t <= leadTicks; t++)
        {
            var tick = new NetTick(t);
            FpsInput input = ScriptedInput(t);
            clientInputs.Push(tick, in input);
            clientPrediction.PredictTick(tick, in input);

            var writer = new NetBitWriter(wire);
            clientInputs.WriteRedundantPacket(ref writer, tick, redundancyCount: 4);
            int len = writer.Flush();
            toServer.Add(new DelayedPacket { DeliverAt = 0.0, Bytes = wire.Slice(0, len).ToArray() });
        }

        for (uint serverStep = 1u; serverStep <= 600u; serverStep++)
        {
            double now = serverStep * (double)FixedDt;
            var clientTick = new NetTick(serverStep + leadTicks);
            var serverTick = new NetTick(serverStep);

            // 1. Client samples & predicts its lead tick and sends redundant input packet.
            FpsInput input = ScriptedInput(clientTick.Value);
            clientInputs.Push(clientTick, in input);
            clientPrediction.PredictTick(clientTick, in input);

            var writer = new NetBitWriter(wire);
            clientInputs.WriteRedundantPacket(ref writer, clientTick, redundancyCount: 4);
            int len = writer.Flush();
            toServer.Add(new DelayedPacket { DeliverAt = now + oneWaySeconds, Bytes = wire.Slice(0, len).ToArray() });

            // 2. Deliver due input packets to server.
            for (int i = toServer.Count - 1; i >= 0; i--)
            {
                if (toServer[i].DeliverAt <= now + 1e-9)
                {
                    var reader = new NetBitReader(toServer[i].Bytes);
                    serverInputs.ReadRedundantPacket(ref reader);
                    toServer.RemoveAt(i);
                }
            }

            // 3. Server consumes authoritative tick, steps simulation, quantizes (quantize-before-step per ADR-0010 §8.9.1), and sends to client.
            Assert.True(serverInputs.TryConsume(serverTick, out FpsInput serverCmd));
            sim.Step(in serverState, in serverCmd, FixedDt, out FpsState steppedServer);
            sim.QuantizeState(in steppedServer, out serverState);
            toClient.Add(new DelayedPacket
            {
                DeliverAt = now + oneWaySeconds,
                ServerTick = serverTick,
                Snapshot = serverState
            });

            // 4. Deliver due snapshots to client and reconcile.
            for (int i = toClient.Count - 1; i >= 0; i--)
            {
                if (toClient[i].DeliverAt <= now + 1e-9)
                {
                    DelayedPacket pkt = toClient[i];
                    toClient.RemoveAt(i);

                    timeSync.RecordSyncSample(
                        clientSendTimeSeconds: now - 2.0 * oneWaySeconds,
                        clientReceiveTimeSeconds: now,
                        serverTick: pkt.ServerTick,
                        clientTickAtReceive: clientTick,
                        tickRateHz: TickRateHz,
                        serverInputBufferDepth: serverInputs.GetBufferedDepth(serverTick));

                    clientPrediction.Reconcile(pkt.ServerTick, in pkt.Snapshot);
                }
            }
        }

        Assert.Equal(0L, clientPrediction.ReconciliationCount);
        Assert.Equal(0L, clientPrediction.TotalReplayedTicks);
        Assert.Equal(0L, serverInputs.MissCount);
        Assert.InRange(timeSync.SmoothedRttSeconds, 0.075, 0.085);
        Assert.InRange(timeSync.TimeDilationFactor, 0.95f, 1.05f);
    }

    [Fact]
    public void FpsReconciliationAndRedundancy_5PctLoss_150msRtt_30msJitter_SubOnePctMissRateAndSmoothConvergence()
    {
        var rng = new Random(20260405);
        var sim = new FpsMovementSimulation();
        var clientPrediction = new PredictionController<FpsInput, FpsState>(sim, FixedDt, capacity: 128);
        var clientInputs = new NetInputBuffer<FpsInput>(capacity: 128);
        var serverInputs = new NetInputBuffer<FpsInput>(capacity: 128);

        var initial = new FpsState
        {
            Position = Vector3.Zero,
            Velocity = Vector3.Zero,
            Rotation = Quaternion.Identity
        };
        clientPrediction.Initialize(new NetTick(0u), in initial);
        FpsState serverState = initial;

        const double baseOneWaySeconds = 0.075; // 150 ms RTT
        const double maxJitterSeconds = 0.030;  // +/- 30 ms jitter
        const uint leadTicks = 8u;              // 75ms + 30ms jitter + buffer margin
        var toServer = new List<DelayedPacket>();
        var toClient = new List<DelayedPacket>();
        Span<byte> wire = stackalloc byte[256];

        // Pre-seed initial lead ticks so the server starts with a healthy buffer.
        for (uint t = 1u; t <= leadTicks; t++)
        {
            var tick = new NetTick(t);
            FpsInput input = ScriptedInput(t);
            clientInputs.Push(tick, in input);
            clientPrediction.PredictTick(tick, in input);
            serverInputs.Push(tick, in input);
        }

        for (uint serverStep = 1u; serverStep <= 600u; serverStep++)
        {
            double now = serverStep * (double)FixedDt;
            var clientTick = new NetTick(serverStep + leadTicks);
            var serverTick = new NetTick(serverStep);

            FpsInput input = ScriptedInput(clientTick.Value);
            clientInputs.Push(clientTick, in input);
            clientPrediction.PredictTick(clientTick, in input);

            // 5% packet loss + 30 ms jitter with 4-tick redundant input packing.
            if (rng.NextDouble() >= 0.05)
            {
                var writer = new NetBitWriter(wire);
                clientInputs.WriteRedundantPacket(ref writer, clientTick, redundancyCount: 4);
                int len = writer.Flush();
                double jitter = (rng.NextDouble() * 2.0 - 1.0) * maxJitterSeconds;
                toServer.Add(new DelayedPacket
                {
                    DeliverAt = now + Math.Max(0.005, baseOneWaySeconds + jitter),
                    Bytes = wire.Slice(0, len).ToArray()
                });
            }

            for (int i = toServer.Count - 1; i >= 0; i--)
            {
                if (toServer[i].DeliverAt <= now + 1e-9)
                {
                    var reader = new NetBitReader(toServer[i].Bytes);
                    serverInputs.ReadRedundantPacket(ref reader);
                    toServer.RemoveAt(i);
                }
            }

            serverInputs.TryConsume(serverTick, out FpsInput serverCmd);
            sim.Step(in serverState, in serverCmd, FixedDt, out serverState);

            // Inject an authoritative knockback impulse on tick 200 to force reconciliation & replay.
            if (serverStep == 200u)
            {
                serverState.Position += new Vector3(1.5f, 0f, -0.75f);
            }

            if (rng.NextDouble() >= 0.05)
            {
                sim.QuantizeState(in serverState, out FpsState quantizedSnapshot);
                double jitter = (rng.NextDouble() * 2.0 - 1.0) * maxJitterSeconds;
                toClient.Add(new DelayedPacket
                {
                    DeliverAt = now + Math.Max(0.005, baseOneWaySeconds + jitter),
                    ServerTick = serverTick,
                    Snapshot = quantizedSnapshot
                });
            }

            for (int i = toClient.Count - 1; i >= 0; i--)
            {
                if (toClient[i].DeliverAt <= now + 1e-9)
                {
                    DelayedPacket pkt = toClient[i];
                    toClient.RemoveAt(i);
                    clientPrediction.Reconcile(pkt.ServerTick, in pkt.Snapshot);
                }
            }

            clientPrediction.DecayVisualError(FixedDt);
        }

        Assert.True(serverInputs.MissRate < 0.01, $"Expected input miss rate < 1%, got {serverInputs.MissRate:P2}.");
        Assert.True(clientPrediction.ReconciliationCount > 0, "Expected knockback impulse to trigger reconciliation.");
        Assert.True(clientPrediction.TotalReplayedTicks > 0, "Expected reconciliation to replay unacked ticks.");
        Assert.True(
            clientPrediction.VisualPositionError.Length() < 0.01f,
            $"Expected visual position error to decay smoothly to ~0, got {clientPrediction.VisualPositionError.Length():F4} m.");
    }

    [Fact]
    public void Capacity_LagCompensation_RejectsOversizedFrameBeforeEvictingHistory()
    {
        var lag = new LagCompensator(historyCapacity: 8, maxEntitiesPerTick: 1);
        var target = new HitboxSnapshot(new NetEntityId(1, 1), new Vector3(0, 0, 5), 1, 0, Vector3.UnitY);
        var tick = new NetTick(1);
        lag.RecordTick(tick, [target]);
        Assert.Throws<ArgumentException>(() => lag.RecordTick(new NetTick(9), [target, target]));
        Assert.True(lag.RaycastRewound(tick, new NetTick(9), Vector3.Zero, Vector3.UnitZ, 10, out LagCompHit hit));
        Assert.Equal(target.NetId, hit.NetId);
    }

    [Fact]
    public void LagCompensation_120msRttStrafingTarget_HitsRewoundAndRejectsTooOld()
    {
        var lagComp = new LagCompensator(historyCapacity: 64, maxEntitiesPerTick: 16, maxUnlagTicks: 15);
        var targetId = new NetEntityId(42, 1);
        const float strafeSpeed = 12f; // 0.2 m per tick at 60 Hz

        // Record 40 ticks of a capsule target strafing along +X at Z = 10.
        for (uint t = 1u; t <= 40u; t++)
        {
            float x = t * strafeSpeed * FixedDt;
            var hitbox = new HitboxSnapshot(
                targetId,
                center: new Vector3(x, 1.0f, 10.0f),
                radius: 0.45f,
                halfHeight: 0.5f,
                axis: Vector3.UnitY);
            lagComp.BeginTick(new NetTick(t));
            Assert.True(lagComp.TryRecordHitbox(new NetTick(t), in hitbox));
        }

        // At server tick 40, shooter has 120 ms RTT (~7 ticks one-way + interp = 8 ticks behind -> tick 32).
        var currentServerTick = new NetTick(40u);
        var shooterViewTick = new NetTick(32u);
        float renderedX = 32u * strafeSpeed * FixedDt; // 6.4 m (live target is at 8.0 m, well clear of 0.45 m radius!)

        Vector3 rayOrigin = new(renderedX, 1.1f, 0f);
        Vector3 rayDir = Vector3.UnitZ;

        // Live tick (40) should MISS because the target has strafed 1.6 m away.
        Assert.False(lagComp.RaycastRewound(currentServerTick, currentServerTick, rayOrigin, rayDir, 50f, out _));

        // Rewound tick (32) MUST HIT cleanly.
        Assert.True(lagComp.RaycastRewound(shooterViewTick, currentServerTick, rayOrigin, rayDir, 50f, out LagCompHit hit));
        Assert.Equal(targetId, hit.NetId);
        Assert.Equal(shooterViewTick, hit.RewoundTick);
        Assert.InRange(hit.Distance, 9.5f, 9.6f);

        // Sub-tick interpolated rewind (32.5) also hits cleanly at midpoint X.
        float midX = 32.5f * strafeSpeed * FixedDt;
        Assert.True(lagComp.RaycastRewound(
            shooterViewTick,
            subTickAlpha: 0.5f,
            currentServerTick,
            new Vector3(midX, 1.0f, 0f),
            rayDir,
            50f,
            out LagCompHit midHit));
        Assert.Equal(targetId, midHit.NetId);

        // Query older than MaxUnlagTicks (40 - 16 = 24) MUST be rejected.
        var tooOldTick = new NetTick(24u);
        float oldX = 24u * strafeSpeed * FixedDt;
        Assert.False(lagComp.RaycastRewound(tooOldTick, currentServerTick, new Vector3(oldX, 1.0f, 0f), rayDir, 50f, out _));

        // Future tick query MUST be rejected.
        Assert.False(lagComp.RaycastRewound(new NetTick(41u), currentServerTick, rayOrigin, rayDir, 50f, out _));
    }

    [Fact]
    public void InterpolationController_SmoothLerpSlerp_AndBoundedExtrapolation()
    {
        var interp = new InterpolationController(
            maxEntities: 16,
            ringCapacity: 8,
            interpolationDelayTicks: 2.0,
            maxExtrapolationTicks: 5.0);

        var id = new NetEntityId(3, 1);
        Quaternion q0 = Quaternion.Identity;
        Quaternion q1 = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI * 0.5f);

        interp.RecordSnapshot(id, new NetTick(10u), new Vector3(0f, 0f, 0f), q0);
        interp.RecordSnapshot(id, new NetTick(20u), new Vector3(10f, 0f, 0f), q1);

        // At serverTickEstimate = 17.0 with delay = 2.0 -> renderTick = 15.0 (midpoint between 10 and 20).
        Assert.True(interp.TrySample(id, currentServerTickEstimate: 17.0, out Vector3 pos, out Quaternion rot));
        Assert.InRange(pos.X, 4.99f, 5.01f);
        Quaternion expectedMid = Quaternion.Slerp(q0, q1, 0.5f);
        Assert.True(MathF.Abs(Quaternion.Dot(rot, expectedMid)) > 0.9999f);

        // Late packet: serverTickEstimate = 40.0 -> renderTick = 38.0 -> clamped to 20 + 5 = 25.0 (x = 15.0).
        Assert.True(interp.TrySample(id, currentServerTickEstimate: 40.0, out Vector3 extrapPos, out _));
        Assert.InRange(extrapPos.X, 14.99f, 15.01f);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void UdpNetTransport_RealLoopback_ServerAndClientReplicateAndDisconnectCleanly()
    {
        using var serverTransport = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions { MaxConnections = 8, AllowInsecureForLocalTesting = true });
        Assert.True(serverTransport.LocalPort > 0);
        using var clientTransport = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            serverTransport.LocalPort,
            new UdpNetTransportOptions { AllowInsecureForLocalTesting = true });

        NetComponentRegistry serverRegistry = NetComponentRegistry.CreateDefault();
        NetComponentRegistry clientRegistry = NetComponentRegistry.CreateDefault();

        using var serverWorld = new EntityWorld(maxEntities: 64);
        using var clientWorld = new EntityWorld(maxEntities: 64);

        var serverRep = new ReplicationManager(ReplicationRole.Server, serverRegistry, maxNetEntities: 64, maxLocalEntities: 64, maxConnections: 8);
        var clientRep = new ReplicationManager(ReplicationRole.Client, clientRegistry, maxNetEntities: 64, maxLocalEntities: 64, maxConnections: 1);

        Entity serverEntity = serverWorld.Spawn("Crate");
        var expectedTransform = new NetTransform3D(
            new Vector3(12.5f, 3.25f, -7.75f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.75f));
        serverWorld.Table<NetTransform3D>().Set(serverEntity.Id, in expectedTransform);
        NetEntityId netId = serverRep.Replicate(serverEntity.Id);

        // Pump real UDP loopback until client connects and receives the replicated entity.
        bool replicated = false;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        uint tick = 1u;
        while (DateTime.UtcNow < deadline)
        {
            serverRep.ProcessTransportEvents(serverTransport, serverWorld);
            serverRep.PollWorld(serverWorld);
            serverRep.FlushTick(serverWorld, serverTransport, new NetTick(tick));

            clientRep.ProcessTransportEvents(clientTransport, clientWorld);
            clientRep.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            tick++;

            if (clientRep.EntityMap.TryGetEntity(netId, out EntityId clientEntityId) &&
                clientWorld.Table<NetTransform3D>().Has(clientEntityId))
            {
                NetTransform3D replicatedTransform = clientWorld.Table<NetTransform3D>().GetRef(clientEntityId);
                if (Vector3.Distance(replicatedTransform.Position, expectedTransform.Position) < 0.05f)
                {
                    replicated = true;
                    break;
                }
            }

            Thread.Sleep(2);
        }

        Assert.True(clientTransport.IsConnected, "Expected UDP client to complete handshake over loopback.");
        Assert.True(replicated, "Expected server entity to replicate to client over real localhost UDP.");

        // Disconnect client and verify server observes the disconnect event cleanly.
        clientTransport.Disconnect(new NetConnectionId(1u));
        bool serverObservedDisconnect = false;
        deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && !serverObservedDisconnect)
        {
            while (serverTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Disconnected)
                {
                    serverObservedDisconnect = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    serverTransport.BufferPool.Return(ev.Packet);
                }
            }

            if (!serverObservedDisconnect)
            {
                Thread.Sleep(2);
            }
        }

        Assert.True(serverObservedDisconnect, "Expected UDP server to observe client disconnect packet.");
    }

    [Fact]
    public void RenderPoseOffset_AndNetworkedPhysics_DecaysSmoothlyWithoutMutatingSimulation()
    {
        using var serverPhysics = new FakePhysicsWorld3D();
        using var clientPhysics = new FakePhysicsWorld3D();

        using var serverWorld = new EntityWorld(maxEntities: 32);
        var captureSystem = new PhysicsReplicationCaptureSystem(serverPhysics, quantizeOnServer: true);
        serverWorld.AddSystem(captureSystem);

        Entity serverCrate = serverWorld.Spawn("Crate");
        serverCrate.Position = new Vector3(4f, 2f, -3f);
        PhysicsBodyHandle serverBody = serverPhysics.AddBody(new BodyState
        {
            Position = new Vector3(4f, 2f, -3f),
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f),
            LinearVelocity = new Vector3(1.5f, 0f, -0.5f),
            AngularVelocity = new Vector3(0f, 0.25f, 0f),
            Awake = true
        });
        serverCrate.Set(new RigidBody3DData(serverBody, BodyMotionType.Dynamic));
        serverCrate.Set(default(NetBodyState));

        // Capture server physics state via batched ReadBodyStates.
        captureSystem.Execute(serverWorld, FixedDt);
        Assert.Equal(1, serverPhysics.ReadBatchCount);

        NetBodyState captured = serverWorld.Table<NetBodyState>().GetRef(serverCrate.Id);
        Assert.False(captured.AtRest);

        // Verify NetBodyStateSerializer round-trips accurately.
        var serializer = new NetBodyStateSerializer();
        Span<byte> wire = stackalloc byte[64];
        var writer = new NetBitWriter(wire);
        serializer.WriteDelta(ref writer, in captured, default, ~0UL);
        int byteLen = writer.Flush();
        var reader = new NetBitReader(wire.Slice(0, byteLen));
        Assert.True(serializer.TryReadDelta(ref reader, default, out NetBodyState wireState));
        Assert.True(Vector3.Distance(wireState.Position, captured.Position) < 0.01f);
        Assert.True(Vector3.Distance(wireState.LinearVelocity, captured.LinearVelocity) < 0.02f);

        // Client world with PhysicsReplicationApplySystem + RenderSyncSystem.
        using var clientWorld = new EntityWorld(maxEntities: 32);
        var scene = new RenderScene();
        var applySystem = new PhysicsReplicationApplySystem(clientPhysics);
        var renderSyncSystem = new RenderSyncSystem(scene);
        clientWorld.AddSystem(applySystem);
        clientWorld.AddSystem(renderSyncSystem);

        // Client simulation transform starts 1.0 m off from authoritative state.
        Vector3 clientSimPos = new(3f, 2f, -3f);
        Entity clientCrate = clientWorld.Spawn("Crate");
        clientCrate.Position = clientSimPos;
        PhysicsBodyHandle clientBody = clientPhysics.AddBody(new BodyState
        {
            Position = clientSimPos,
            Rotation = Quaternion.Identity,
            LinearVelocity = Vector3.Zero,
            AngularVelocity = Vector3.Zero,
            Awake = true
        });
        clientCrate.Set(new RigidBody3DData(clientBody, BodyMotionType.Dynamic));
        clientCrate.Set(CameraData.CreateFirstPerson());
        clientCrate.Set(wireState);

        // First update: applies authoritative state via batched WriteBodyStates, records RenderPoseOffset,
        // leaves simulation TransformStorage untouched, and applies RenderPoseOffset in RenderSyncSystem!
        applySystem.Execute(clientWorld, FixedDt);
        clientWorld.Transforms.PropagateWorldMatrices();
        renderSyncSystem.Execute(clientWorld, FixedDt);

        Assert.Equal(1, clientPhysics.WriteBatchCount);
        Assert.True(Vector3.Distance(wireState.Position, clientCrate.Position) < 0.001f); // Simulation transform equals authoritative pose (no RenderPoseOffset pollution)!
        Assert.True(clientWorld.Table<RenderPoseOffset>().Has(clientCrate.Id));
        float initialOffsetLen = clientWorld.Table<RenderPoseOffset>().GetRef(clientCrate.Id).PositionOffset.Length();
        Assert.InRange(initialOffsetLen, 0.5f, 1.05f);

        // RenderScene camera position MUST reflect simulation position + RenderPoseOffset!
        Vector3 renderedPos = scene.Camera.Position;
        Assert.True(
            Vector3.Distance(renderedPos, clientCrate.Position + clientWorld.Table<RenderPoseOffset>().GetRef(clientCrate.Id).PositionOffset) < 0.01f,
            "Expected RenderSyncSystem to compose RenderPoseOffset into RenderScene transform.");

        // After 60 frames (~1 s) of decay, RenderPoseOffset decays smoothly to ~0 without mutating simulation TransformStorage.
        Vector3 simPosBeforeDecay = clientCrate.Position;
        for (int i = 0; i < 60; i++)
        {
            PhysicsReplicationApplySystem.DecayRenderPoseOffsets(clientWorld, FixedDt);
            renderSyncSystem.Execute(clientWorld, FixedDt);
        }

        Assert.True(
            clientWorld.Table<RenderPoseOffset>().GetRef(clientCrate.Id).PositionOffset.Length() < 0.005f,
            "Expected RenderPoseOffset to decay smoothly toward zero.");
        Assert.Equal(simPosBeforeDecay, clientCrate.Position);

        // Verify WriteBodyStates deactivates body when an AtRest state arrives.
        NetBodyState restingState = wireState;
        restingState.LinearVelocity = Vector3.Zero;
        restingState.AngularVelocity = Vector3.Zero;
        restingState.AtRest = true;
        clientCrate.Set(restingState);
        applySystem.Execute(clientWorld, FixedDt);
        Assert.True(clientPhysics.DeactivateCount >= 1);
        Assert.False(clientPhysics.IsAwake(clientBody));
    }

    [Fact]
    public void Wave2_SteadyState_ZeroAllocations()
    {
        var sim = new FpsMovementSimulation();
        var prediction = new PredictionController<FpsInput, FpsState>(sim, FixedDt, capacity: 64);
        var clientInputs = new NetInputBuffer<FpsInput>(capacity: 64);
        var serverInputs = new NetInputBuffer<FpsInput>(capacity: 64);
        var timeSync = new NetTimeSync();
        var interp = new InterpolationController(maxEntities: 16, ringCapacity: 16);
        var lagComp = new LagCompensator(historyCapacity: 64, maxEntitiesPerTick: 16, maxUnlagTicks: 15);
        var bodySerializer = new NetBodyStateSerializer();

        var initial = new FpsState { Position = Vector3.Zero, Velocity = Vector3.Zero, Rotation = Quaternion.Identity };
        prediction.Initialize(new NetTick(0u), in initial);
        FpsState serverState = initial;

        byte[] packetScratch = new byte[256];
        var remoteId = new NetEntityId(7, 1);

        void RunTick(uint t)
        {
            var tick = new NetTick(t);
            FpsInput input = ScriptedInput(t);

            clientInputs.Push(tick, in input);
            prediction.PredictTick(tick, in input);

            var writer = new NetBitWriter(packetScratch);
            clientInputs.WriteRedundantPacket(ref writer, tick, redundancyCount: 4);
            int bytes = writer.Flush();

            var reader = new NetBitReader(packetScratch.AsSpan(0, bytes));
            serverInputs.ReadRedundantPacket(ref reader);
            serverInputs.TryConsume(tick, out FpsInput consumed);
            sim.Step(in serverState, in consumed, FixedDt, out serverState);
            sim.QuantizeState(in serverState, out FpsState quantized);

            prediction.Reconcile(tick, in quantized);
            prediction.DecayVisualError(FixedDt);

            timeSync.RecordSyncSample(t * 0.016 - 0.08, t * 0.016, tick, tick, TickRateHz, serverInputBufferDepth: 2);

            interp.RecordSnapshot(remoteId, tick, quantized.Position, quantized.Rotation);
            interp.TrySample(remoteId, t, out _, out _);

            var hb = new HitboxSnapshot(remoteId, quantized.Position + Vector3.UnitZ * 5f, 0.5f, 0.5f);
            lagComp.BeginTick(tick);
            lagComp.TryRecordHitbox(tick, in hb);
            lagComp.RaycastRewound(tick, tick, Vector3.Zero, Vector3.UnitZ, 50f, out _);

            var bodyState = new NetBodyState
            {
                Position = quantized.Position,
                Rotation = quantized.Rotation,
                LinearVelocity = quantized.Velocity,
                AngularVelocity = Vector3.Zero,
                AtRest = false
            };
            var bw = new NetBitWriter(packetScratch);
            bodySerializer.WriteDelta(ref bw, in bodyState, default, ~0UL);
            int blen = bw.Flush();
            var br = new NetBitReader(packetScratch.AsSpan(0, blen));
            bodySerializer.TryReadDelta(ref br, default, out _);
        }

        // Warm up JIT & ring buffers.
        for (uint t = 1u; t <= 32u; t++)
        {
            RunTick(t);
        }

        AllocationGate.AssertZeroAllocation(() =>
        {
            for (uint t = 33u; t <= 152u; t++)
            {
                RunTick(t);
            }
        });
    }

    [Fact]
    public void B1_PhysicsReplication_30HzSnapshotsWith60HzClientTick_AdvancesEveryTickWithoutStaleFreezes()
    {
        using var clientPhysics = new FakePhysicsWorld3D();
        using var clientWorld = new EntityWorld(maxEntities: 16);
        var applySystem = new PhysicsReplicationApplySystem(clientPhysics);
        clientWorld.AddSystem(applySystem);

        const float speed = 6.0f; // 0.1 m per 60 Hz tick
        var velocity = new Vector3(speed, 0f, 0f);

        Entity crate = clientWorld.Spawn("MovingCrate");
        PhysicsBodyHandle body = clientPhysics.AddBody(new BodyState
        {
            Position = Vector3.Zero,
            Rotation = Quaternion.Identity,
            LinearVelocity = velocity,
            AngularVelocity = Vector3.Zero,
            Awake = true
        });
        crate.Set(new RigidBody3DData(body, BodyMotionType.Dynamic));
        crate.Set(new NetBodyState(Vector3.Zero, Quaternion.Identity, velocity, Vector3.Zero, atRest: false, new NetTick(1u)));

        float prevX = -1f;
        int intermediateTicksWithZeroWrites = 0;
        int snapshotTicksWithOneWrite = 0;

        // Run 20 ticks at 60 Hz while snapshots only arrive at 30 Hz (every even tick, 1 tick old).
        for (uint t = 1u; t <= 20u; t++)
        {
            if (t % 2u == 0u)
            {
                // Deliver a new 30 Hz snapshot captured at tick (t - 1), so ageTicks == 1.
                var snapTick = new NetTick(t - 1u);
                var snapPos = new Vector3((t - 1u) * speed * FixedDt, 0f, 0f);
                crate.Set(new NetBodyState(snapPos, Quaternion.Identity, velocity, Vector3.Zero, atRest: false, snapTick));
            }

            applySystem.CurrentTick = new NetTick(t);
            applySystem.Execute(clientWorld, FixedDt);

            if (t == 1u || t % 2u == 0u)
            {
                Assert.Equal(1, applySystem.LastAppliedBodyCount);
                snapshotTicksWithOneWrite++;
            }
            else
            {
                // Intermediate 60 Hz tick: stale snapshot MUST NOT overwrite local physics!
                Assert.Equal(0, applySystem.LastAppliedBodyCount);
                intermediateTicksWithZeroWrites++;
            }

            // Local physics simulates forward every 60 Hz tick.
            clientPhysics.Step(FixedDt);
            float currentX = clientPhysics.GetPosition(body).X;

            Assert.True(
                currentX > prevX + 0.05f,
                $"Expected body to advance strictly on tick {t} without freezing/rewinding to stale snapshot (prevX={prevX:F3}, currentX={currentX:F3}).");
            prevX = currentX;
        }

        Assert.True(intermediateTicksWithZeroWrites >= 9);
        Assert.True(snapshotTicksWithOneWrite >= 10);
    }

    [Fact]
    public void B2_LagCompensation_IgnoreEntity_ExcludesShooterInsideOwnCapsuleAndHitsTarget()
    {
        var lagComp = new LagCompensator(historyCapacity: 64, maxEntitiesPerTick: 16, maxUnlagTicks: 15);
        var shooterId = new NetEntityId(1, 1);
        var targetId = new NetEntityId(2, 1);

        var shotTick = new NetTick(30u);
        var currentServerTick = new NetTick(35u);

        lagComp.BeginTick(shotTick);
        Assert.True(lagComp.TryRecordHitbox(shotTick, new HitboxSnapshot(
            shooterId,
            center: new Vector3(0f, 1.0f, 0f),
            radius: 0.5f,
            halfHeight: 0.8f,
            axis: Vector3.UnitY)));
        Assert.True(lagComp.TryRecordHitbox(shotTick, new HitboxSnapshot(
            targetId,
            center: new Vector3(0f, 1.0f, 10.0f),
            radius: 0.5f,
            halfHeight: 0.8f,
            axis: Vector3.UnitY)));

        // Shooter fires from inside their own rewound capsule toward the target ahead along +Z.
        Vector3 eyeOrigin = new(0f, 1.2f, 0f);
        Vector3 aimDir = Vector3.UnitZ;

        // Without ignoreEntity, ray starts inside shooter capsule and hits shooter at distance 0.
        Assert.True(lagComp.RaycastRewound(shotTick, currentServerTick, eyeOrigin, aimDir, 50f, out LagCompHit selfHit));
        Assert.Equal(shooterId, selfHit.NetId);

        // With ignoreEntity: shooterId, shooter is skipped and target is hit cleanly!
        Assert.True(lagComp.RaycastRewound(shotTick, currentServerTick, eyeOrigin, aimDir, 50f, out LagCompHit targetHit, ignoreEntity: shooterId));
        Assert.Equal(targetId, targetHit.NetId);
        Assert.InRange(targetHit.Distance, 9.4f, 9.6f);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void B3_UdpNetTransport_Oversized2048ByteGarbageDatagram_ServerStaysAliveAndContinuesReplicating()
    {
        using var serverTransport = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions { MaxConnections = 8, AllowInsecureForLocalTesting = true });
        using var clientTransport = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            serverTransport.LocalPort,
            new UdpNetTransportOptions { AllowInsecureForLocalTesting = true });

        NetComponentRegistry serverRegistry = NetComponentRegistry.CreateDefault();
        NetComponentRegistry clientRegistry = NetComponentRegistry.CreateDefault();
        using var serverWorld = new EntityWorld(maxEntities: 32);
        using var clientWorld = new EntityWorld(maxEntities: 32);
        var serverRep = new ReplicationManager(ReplicationRole.Server, serverRegistry, maxNetEntities: 32, maxLocalEntities: 32, maxConnections: 8);
        var clientRep = new ReplicationManager(ReplicationRole.Client, clientRegistry, maxNetEntities: 32, maxLocalEntities: 32, maxConnections: 1);

        Entity serverEntity = serverWorld.Spawn("Crate");
        serverWorld.Table<NetTransform3D>().Set(serverEntity.Id, new NetTransform3D(new Vector3(1f, 2f, 3f), Quaternion.Identity));
        NetEntityId netId = serverRep.Replicate(serverEntity.Id);

        // Establish connection first.
        uint tick = 1u;
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && !clientTransport.IsConnected)
        {
            serverRep.ProcessTransportEvents(serverTransport, serverWorld);
            serverRep.PollWorld(serverWorld);
            serverRep.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientRep.ProcessTransportEvents(clientTransport, clientWorld);
            clientRep.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            tick++;
            Thread.Sleep(2);
        }

        Assert.True(clientTransport.IsConnected);

        // Blast a 2,048-byte garbage UDP datagram (exceeds recv buffer -> SocketError.MessageSize) at the server port.
        using (var attacker = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            byte[] oversizedGarbage = new byte[2048];
            for (int i = 0; i < oversizedGarbage.Length; i++)
            {
                oversizedGarbage[i] = (byte)(i * 37 + 13);
            }

            attacker.SendTo(oversizedGarbage, new IPEndPoint(IPAddress.Loopback, serverTransport.LocalPort));
        }

        // Update entity position on server and verify server stays alive and continues replicating cleanly!
        var updatedPos = new Vector3(25.5f, 4.0f, -11.25f);
        serverWorld.Table<NetTransform3D>().Set(serverEntity.Id, new NetTransform3D(updatedPos, Quaternion.Identity));

        bool updatedReplicated = false;
        deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            serverRep.ProcessTransportEvents(serverTransport, serverWorld);
            serverRep.PollWorld(serverWorld);
            serverRep.FlushTick(serverWorld, serverTransport, new NetTick(tick));
            clientRep.ProcessTransportEvents(clientTransport, clientWorld);
            clientRep.FlushTick(clientWorld, clientTransport, new NetTick(tick));
            tick++;

            if (clientRep.EntityMap.TryGetEntity(netId, out EntityId clientEntityId) &&
                clientWorld.Table<NetTransform3D>().Has(clientEntityId))
            {
                if (Vector3.Distance(clientWorld.Table<NetTransform3D>().GetRef(clientEntityId).Position, updatedPos) < 0.05f)
                {
                    updatedReplicated = true;
                    break;
                }
            }

            Thread.Sleep(2);
        }

        Assert.True(updatedReplicated, "Expected server to survive 2048-byte garbage datagram and continue replicating.");
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void B4_UdpNetTransport_StatelessChallengeCookie_AndPerSessionSaltRejectsSpoofedDisconnectAndConnectFlood()
    {
        const uint protocolMagic = 0xA1B0_5544u;
        const uint connectToken = 0xA1B0_0002u;
        const byte packetConnectRequest = 0x01;
        const byte packetDisconnect = 0x05;

        using var serverTransport = UdpNetTransport.CreateServer(
            IPAddress.Loopback,
            port: 0,
            new UdpNetTransportOptions { MaxConnections = 64, ConnectToken = connectToken, AllowInsecureForLocalTesting = true });
        var serverEp = new IPEndPoint(IPAddress.Loopback, serverTransport.LocalPort);

        // 1. Send 65 spoofed ConnectRequests from 65 different ports WITHOUT echoing the challenge cookie.
        var spoofSockets = new List<Socket>(65);
        try
        {
            byte[] req = new byte[17];
            req[0] = packetConnectRequest;
            BinaryPrimitives.WriteUInt32LittleEndian(req.AsSpan(1, 4), protocolMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(req.AsSpan(5, 4), connectToken);

            for (int i = 0; i < 65; i++)
            {
                var sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                spoofSockets.Add(sock);
                BinaryPrimitives.WriteUInt64LittleEndian(req.AsSpan(9, 8), (ulong)(i + 1000));
                sock.SendTo(req, serverEp);
            }

            // Pump server for 50 ms so all 65 ConnectRequests are processed.
            DateTime floodWait = DateTime.UtcNow.AddMilliseconds(50);
            while (DateTime.UtcNow < floodWait)
            {
                while (serverTransport.TryPollEvent(out NetTransportEvent ev))
                {
                    if (ev.Kind == NetTransportEventKind.Data)
                    {
                        serverTransport.BufferPool.Return(ev.Packet);
                    }
                }

                Thread.Sleep(2);
            }

            // ZERO peer slots must have been allocated!
            Assert.Equal(0, serverTransport.ActivePeerCount);
        }
        finally
        {
            foreach (Socket s in spoofSockets)
            {
                s.Dispose();
            }
        }

        // 2. Legitimate client must still connect cleanly despite the 65-port flood.
        using var clientTransport = UdpNetTransport.CreateClient(
            IPAddress.Loopback,
            serverTransport.LocalPort,
            new UdpNetTransportOptions { ConnectToken = connectToken, AllowInsecureForLocalTesting = true });
        bool serverAccepted = false;
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline && (!clientTransport.IsConnected || !serverAccepted))
        {
            while (serverTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Connected)
                {
                    serverAccepted = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    serverTransport.BufferPool.Return(ev.Packet);
                }
            }

            while (clientTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    clientTransport.BufferPool.Return(ev.Packet);
                }
            }

            Thread.Sleep(2);
        }

        Assert.True(clientTransport.IsConnected);
        Assert.True(serverAccepted);
        Assert.Equal(1, serverTransport.ActivePeerCount);

        // 3. Send spoofed Disconnect packets (wrong salt and legacy 9-byte disconnect) -> player MUST stay connected!
        using (var spoofer = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
        {
            byte[] wrongSaltDisconnect = new byte[17];
            wrongSaltDisconnect[0] = packetDisconnect;
            BinaryPrimitives.WriteUInt32LittleEndian(wrongSaltDisconnect.AsSpan(1, 4), protocolMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(wrongSaltDisconnect.AsSpan(5, 4), 1u);
            BinaryPrimitives.WriteUInt64LittleEndian(wrongSaltDisconnect.AsSpan(9, 8), 0xDEAD_BEEF_CAFE_BABEUL);
            spoofer.SendTo(wrongSaltDisconnect, serverEp);
            spoofer.SendTo(wrongSaltDisconnect, new IPEndPoint(IPAddress.Loopback, clientTransport.LocalPort));

            // Also send a truncated 9-byte spoofed disconnect.
            spoofer.SendTo(wrongSaltDisconnect.AsSpan(0, 9), serverEp);
            spoofer.SendTo(wrongSaltDisconnect.AsSpan(0, 9), new IPEndPoint(IPAddress.Loopback, clientTransport.LocalPort));
        }

        bool unexpectedDisconnect = false;
        DateTime spoofWait = DateTime.UtcNow.AddMilliseconds(50);
        while (DateTime.UtcNow < spoofWait)
        {
            while (serverTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Disconnected)
                {
                    unexpectedDisconnect = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    serverTransport.BufferPool.Return(ev.Packet);
                }
            }

            while (clientTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Disconnected)
                {
                    unexpectedDisconnect = true;
                }
                else if (ev.Kind == NetTransportEventKind.Data)
                {
                    clientTransport.BufferPool.Return(ev.Packet);
                }
            }

            Thread.Sleep(2);
        }

        Assert.False(unexpectedDisconnect, "Spoofed Disconnect packet must never kick a connected peer.");
        Assert.Equal(1, serverTransport.ActivePeerCount);
        Assert.True(clientTransport.IsConnected);

        // 4. N6: Explicit Disconnect() stops auto-reconnect.
        clientTransport.Disconnect(new NetConnectionId(1u));
        DateTime reconnectCheck = DateTime.UtcNow.AddMilliseconds(250);
        while (DateTime.UtcNow < reconnectCheck)
        {
            while (serverTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    serverTransport.BufferPool.Return(ev.Packet);
                }
            }

            while (clientTransport.TryPollEvent(out NetTransportEvent ev))
            {
                if (ev.Kind == NetTransportEventKind.Data)
                {
                    clientTransport.BufferPool.Return(ev.Packet);
                }
            }

            Thread.Sleep(5);
        }

        Assert.False(clientTransport.IsConnected, "Explicit Disconnect() must not auto-reconnect.");
        Assert.Equal(0, serverTransport.ActivePeerCount);
    }

    [Fact]
    public void N1_PredictionController_ThreeSecondServerFreezeExceedingCapacity_SnapsCleanlyWithoutRingCorruption()
    {
        var sim = new FpsMovementSimulation();
        var prediction = new PredictionController<FpsInput, FpsState>(sim, FixedDt, capacity: 64);

        var initial = new FpsState
        {
            Position = Vector3.Zero,
            Velocity = Vector3.Zero,
            Rotation = Quaternion.Identity
        };
        prediction.Initialize(new NetTick(0u), in initial);

        // Simulate 3 seconds (180 ticks > 64 ring capacity) of local prediction while server is frozen at tick 10.
        for (uint t = 1u; t <= 180u; t++)
        {
            FpsInput input = ScriptedInput(t);
            prediction.PredictTick(new NetTick(t), in input);
        }

        Assert.Equal(new NetTick(180u), prediction.CurrentTick);

        // Authoritative server finally recovers and sends snapshot for tick 10 (170 ticks behind > Capacity 64).
        var serverTick = new NetTick(10u);
        var authoritativeState = new FpsState
        {
            Position = new Vector3(2.5f, 0f, -1.25f),
            Velocity = new Vector3(3.0f, 0f, 0f),
            Rotation = Quaternion.Identity
        };
        sim.QuantizeState(in authoritativeState, out FpsState quantizedAuth);

        Assert.True(prediction.Reconcile(serverTick, in authoritativeState));
        Assert.Equal(serverTick, prediction.CurrentTick);
        Assert.True(Vector3.Distance(quantizedAuth.Position, prediction.CurrentState.Position) < 0.001f);
        Assert.Equal(Vector3.Zero, prediction.VisualPositionError);
        Assert.Equal(0L, prediction.TotalReplayedTicks);

        // Verify ring is completely clean: old overwritten ticks are invalidated, and subsequent predictions work cleanly.
        Assert.False(prediction.TryGetPredictedState(new NetTick(180u), out _));
        Assert.True(prediction.TryGetPredictedState(serverTick, out _));

        FpsInput nextInput = ScriptedInput(11u);
        FpsState predicted11 = prediction.PredictTick(new NetTick(11u), in nextInput);
        Assert.Equal(new NetTick(11u), prediction.CurrentTick);
        Assert.True(prediction.TryGetPredictedState(new NetTick(11u), out FpsState stored11));
        Assert.Equal(predicted11.Position, stored11.Position);
    }

    [Fact]
    public void N2_NetInputBuffer_FarFutureInputPacket100TicksAhead_RejectedWithoutCorruptingLatestTickOrDepth()
    {
        var serverInputs = new NetInputBuffer<FpsInput>(capacity: 64);
        var attackerInputs = new NetInputBuffer<FpsInput>(capacity: 128);
        var serverTick = new NetTick(20u);

        // Populate a few legitimate buffered inputs (ticks 21..23).
        for (uint t = 21u; t <= 23u; t++)
        {
            FpsInput validCmd = ScriptedInput(t);
            serverInputs.Push(new NetTick(t), in validCmd);
        }

        Assert.Equal(new NetTick(23u), serverInputs.LatestTick);
        Assert.Equal(3, serverInputs.GetBufferedDepth(serverTick));

        // Attacker crafts a redundant packet claiming to be 100 ticks in the future (tick 120, outside (20, 84)).
        var maliciousTick = new NetTick(120u);
        var maliciousCmd = new FpsInput { MoveX = 127, MoveZ = 127, Buttons = 1 };
        attackerInputs.Push(maliciousTick, in maliciousCmd);

        Span<byte> wire = stackalloc byte[64];
        var writer = new NetBitWriter(wire);
        attackerInputs.WriteRedundantPacket(ref writer, maliciousTick, redundancyCount: 4);
        int len = writer.Flush();

        var reader = new NetBitReader(wire.Slice(0, len));
        int inserted = serverInputs.ReadRedundantPacket(ref reader, serverTick);

        Assert.Equal(0, inserted);
        Assert.Equal(new NetTick(23u), serverInputs.LatestTick);
        Assert.Equal(3, serverInputs.GetBufferedDepth(serverTick));
        Assert.False(serverInputs.TryGet(maliciousTick, out _));
    }

    private sealed class FakePhysicsWorld3D : IPhysicsWorld3D
    {
        private readonly List<BodyState> _states = new();

        public int ReadBatchCount { get; private set; }
        public int WriteBatchCount { get; private set; }
        public int DeactivateCount { get; private set; }

        public Vector3 Gravity { get; set; } = new(0f, -9.81f, 0f);
        public int BodyCount => _states.Count;
        public int ActiveBodyCount => _states.Count;
        public int ActiveSoftBodyCount => 0;
        public int ConstraintCount => 0;

        public PhysicsBodyHandle AddBody(BodyState state)
        {
            _states.Add(state);
            return new PhysicsBodyHandle((uint)_states.Count);
        }

        public PhysicsBodyHandle CreateBody(in RigidBody3DDesc desc) =>
            AddBody(new BodyState { Position = desc.Position, Rotation = desc.Rotation, Awake = true });

        public PhysicsBodyHandle CreateTriangleMeshBody(ReadOnlySpan<Vector3> vertices, ReadOnlySpan<uint> indices, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0) =>
            AddBody(new BodyState { Position = position, Rotation = rotation, Awake = false });

        public PhysicsBodyHandle CreateConvexHullBody(ReadOnlySpan<Vector3> points, BodyMotionType motionType, Vector3 position, Quaternion rotation, float friction = 0.5f, float restitution = 0.1f, byte layer = 0, ulong userData = 0) =>
            AddBody(new BodyState { Position = position, Rotation = rotation, Awake = motionType == BodyMotionType.Dynamic });

        public PhysicsBodyHandle CreateSoftBodyCloth(in SoftBodyCloth3DDesc desc) => PhysicsBodyHandle.Invalid;
        public void DestroyBody(PhysicsBodyHandle handle) { }
        public bool IsAwake(PhysicsBodyHandle handle) => _states[(int)handle.Value - 1].Awake;
        public Vector3 GetPosition(PhysicsBodyHandle handle) => _states[(int)handle.Value - 1].Position;
        public Quaternion GetRotation(PhysicsBodyHandle handle) => _states[(int)handle.Value - 1].Rotation;

        public void SetPositionAndRotation(PhysicsBodyHandle handle, Vector3 position, Quaternion rotation)
        {
            int idx = (int)handle.Value - 1;
            BodyState s = _states[idx];
            s.Position = position;
            s.Rotation = rotation;
            _states[idx] = s;
        }

        public Vector3 GetLinearVelocity(PhysicsBodyHandle handle) => _states[(int)handle.Value - 1].LinearVelocity;
        public void SetLinearVelocity(PhysicsBodyHandle handle, Vector3 velocity)
        {
            int idx = (int)handle.Value - 1;
            BodyState s = _states[idx];
            s.LinearVelocity = velocity;
            _states[idx] = s;
        }

        public Vector3 GetAngularVelocity(PhysicsBodyHandle handle) => _states[(int)handle.Value - 1].AngularVelocity;
        public void SetAngularVelocity(PhysicsBodyHandle handle, Vector3 angularVelocity)
        {
            int idx = (int)handle.Value - 1;
            BodyState s = _states[idx];
            s.AngularVelocity = angularVelocity;
            _states[idx] = s;
        }

        public void MoveKinematic(PhysicsBodyHandle handle, Vector3 targetPosition, Quaternion targetRotation, float deltaTimeSeconds) =>
            SetPositionAndRotation(handle, targetPosition, targetRotation);

        public void SetGravityFactor(PhysicsBodyHandle handle, float gravityFactor) { }
        public void ActivateBody(PhysicsBodyHandle handle)
        {
            int idx = (int)handle.Value - 1;
            BodyState s = _states[idx];
            s.Awake = true;
            _states[idx] = s;
        }

        public void DeactivateBody(PhysicsBodyHandle handle)
        {
            int idx = (int)handle.Value - 1;
            BodyState s = _states[idx];
            s.Awake = false;
            _states[idx] = s;
            DeactivateCount++;
        }

        public void ReadBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, Span<BodyState> states)
        {
            ReadBatchCount++;
            for (int i = 0; i < bodies.Length; i++)
            {
                states[i] = _states[(int)bodies[i].Value - 1];
            }
        }

        public void WriteBodyStates(ReadOnlySpan<PhysicsBodyHandle> bodies, ReadOnlySpan<BodyState> states)
        {
            WriteBatchCount++;
            for (int i = 0; i < bodies.Length; i++)
            {
                _states[(int)bodies[i].Value - 1] = states[i];
                if (!states[i].Awake)
                {
                    DeactivateBody(bodies[i]);
                }
            }
        }

        public ulong GetUserData(PhysicsBodyHandle handle) => 0UL;
        public void AddForce(PhysicsBodyHandle handle, Vector3 force) { }
        public void AddImpulse(PhysicsBodyHandle handle, Vector3 impulse) { }
        public void AddAngularImpulse(PhysicsBodyHandle handle, Vector3 angularImpulse) { }
        public void SetLayerCollision(byte layerA, byte layerB, bool enabled) { }
        public void IgnoreCollision(PhysicsBodyHandle bodyA, PhysicsBodyHandle bodyB, bool ignore) { }
        public PhysicsCharacterHandle CreateCharacter(in Character3DDesc desc) => PhysicsCharacterHandle.Invalid;
        public void UpdateCharacter(PhysicsCharacterHandle handle, float deltaTimeSeconds, Vector3 desiredVelocity) { }
        public Vector3 GetCharacterPosition(PhysicsCharacterHandle handle) => Vector3.Zero;
        public void SetCharacterPosition(PhysicsCharacterHandle handle, Vector3 position) { }
        public Vector3 GetCharacterVelocity(PhysicsCharacterHandle handle) => Vector3.Zero;
        public void SetCharacterVelocity(PhysicsCharacterHandle handle, Vector3 velocity) { }
        public CharacterGroundState GetGroundState(PhysicsCharacterHandle handle) => CharacterGroundState.OnGround;
        public void SetCharacterUp(PhysicsCharacterHandle handle, Vector3 up) { }
        public PhysicsBodyHandle GetCharacterInnerBody(PhysicsCharacterHandle handle) => PhysicsBodyHandle.Invalid;
        public void DestroyCharacter(PhysicsCharacterHandle handle) { }
        public PhysicsConstraintHandle CreateDistanceConstraint(in DistanceConstraint3DDesc desc) => PhysicsConstraintHandle.Invalid;
        public PhysicsConstraintHandle CreateHingeConstraint(in HingeConstraint3DDesc desc) => PhysicsConstraintHandle.Invalid;
        public PhysicsConstraintHandle CreatePointConstraint(in PointConstraint3DDesc desc) => PhysicsConstraintHandle.Invalid;
        public PhysicsConstraintHandle CreateSwingTwistConstraint(in SwingTwistConstraint3DDesc desc) => PhysicsConstraintHandle.Invalid;
        public void SetJointDrive(PhysicsConstraintHandle constraint, in JointDrive drive) { }
        public void SetJointDrives(ReadOnlySpan<PhysicsConstraintHandle> constraints, ReadOnlySpan<JointDrive> drives) { }
        public void DestroyConstraint(PhysicsConstraintHandle handle) { }
        public bool TryDequeueContactEvent(out ContactEvent3D contactEvent)
        {
            contactEvent = default;
            return false;
        }
        public void DrainContactEvents() { }
        public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, out RaycastHit3D hit)
        {
            hit = default;
            return false;
        }
        public bool TryRaycast(Vector3 origin, Vector3 direction, float maxDistance, in RaycastFilter3D filter, out RaycastHit3D hit)
        {
            hit = default;
            return false;
        }
        public void Step(float deltaTimeSeconds)
        {
            for (int i = 0; i < _states.Count; i++)
            {
                BodyState s = _states[i];
                if (s.Awake)
                {
                    s.Position += s.LinearVelocity * deltaTimeSeconds;
                    _states[i] = s;
                }
            }
        }
        public void ShiftOrigin(Vector3 localShiftDelta)
        {
            for (int i = 0; i < _states.Count; i++)
            {
                BodyState s = _states[i];
                s.Position += localShiftDelta;
                _states[i] = s;
            }
        }
        public void Dispose() { }
    }
}
