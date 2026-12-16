using System.Numerics;
using System.Xml.Linq;
using Aibou.Core.Math;
using Aibou.GameTest;
using Aibou.GameTest.World;
using Aibou.Input;
using Aibou.Levels;
using Aibou.Networking;
using Aibou.Platform;
using Aibou.World;
using Aibou.World.Networking;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GameTestFrameworkTests
{
    [Fact]
    [GameTest(TimeoutTicks = 120, FixedDeltaTime = 1f / 60f, Seed = 42)]
    public void WorldFixture_PlayerMovesIntoRangeAndAttacksEnemy_DespawnsEnemy()
    {
        using var fixture = new WorldGameTestFixture(testName: nameof(WorldFixture_PlayerMovesIntoRangeAndAttacksEnemy_DespawnsEnemy), seed: 42);

        InputActionMap gameplay = fixture.Input.CreateActionMap("Gameplay");
        InputActionId moveId = gameplay.AddButton("Move", InputBinding.FromKey(KeyCode.D));
        InputActionId attackId = gameplay.AddButton("Attack", InputBinding.FromKey(KeyCode.Space));
        fixture.Input.PushContext("Gameplay");

        Entity player = fixture.Spawn("Player", new Transform(new Vector3(0f, 0f, 0f), Quaternion.Identity, Vector3.One));
        Entity enemy = fixture.Spawn("Enemy", new Transform(new Vector3(3.0f, 0f, 0f), Quaternion.Identity, Vector3.One));

        fixture.World.AddSystem(new CombatSystem(fixture.Input, moveId, attackId, player.Id, enemy.Id));

        // Hold Move for 35 ticks (~3.5 units at 6 u/s) so Player enters attack range (< 1.0 unit), then trigger Attack.
        fixture.Context.HoldAction("Move", durationTicks: 35);
        fixture.Context.ScheduleAt(36, () => fixture.Context.PressAction("Attack"));

        fixture.SucceedWhen(() => !fixture.World.IsAlive(enemy.Id), timeoutTicks: 120, message: "Enemy should be despawned after player moves into range and attacks.");

        Assert.True(fixture.World.IsAlive(player.Id));
        Assert.False(fixture.World.IsAlive(enemy.Id));
        Assert.True(fixture.GetPosition(player.Id).X > 2.0f);
        Assert.Equal(2, fixture.Context.RecordedInputs.Count);
    }

    [Fact]
    [GameTest(LevelUri = "levels/signal_door.aiboulvl.json", TimeoutTicks = 60)]
    public async Task WorldFixture_LoadsLevelJsonWithSignalBusConnection_DeliversSignalToTarget()
    {
        using var fixture = new WorldGameTestFixture(testName: nameof(WorldFixture_LoadsLevelJsonWithSignalBusConnection_DeliversSignalToTarget));

        var document = new LevelDocument
        {
            Version = 1,
            Name = "SignalDoorFixture",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "PressurePlate",
                    Transform = new LevelTransformDesc { Position = new Vector3(0f, 0f, 0f) },
                },
                new LevelEntityDesc
                {
                    Id = "Gate",
                    Transform = new LevelTransformDesc { Position = new Vector3(5f, 0f, 0f) },
                },
            ],
            Connections =
            [
                new LevelConnectionDesc
                {
                    From = "PressurePlate",
                    Output = "Pressed",
                    To = "Gate",
                    Input = "Open",
                    Delay = 0.05f,
                },
            ],
        };

        string levelJson = LevelLoader.SerializeJson(document);
        LevelInstance loaded = await fixture.LoadLevelJsonAsync(levelJson);

        Assert.Equal("SignalDoorFixture", loaded.Name);
        Assert.True(fixture.TryFindEntity("PressurePlate", out EntityId plateId));
        Assert.True(fixture.TryFindEntity("Gate", out EntityId gateId));

        var signalWatcher = new GateSignalWatcherSystem(gateId, SignalId.From("Open"));
        fixture.World.AddSystem(signalWatcher);

        fixture.World.Signals.Emit(new Signal(plateId, EntityId.Invalid, SignalId.From("Pressed"), Value: 1f));

        fixture.SucceedWhen(() => signalWatcher.Opened, timeoutTicks: 60, message: "Gate should receive delayed Open signal from PressurePlate.");
        Assert.Equal(1f, signalWatcher.LastValue);
    }

    [Fact]
    [GameTest(Clients = 2, DedicatedServer = true, TimeoutTicks = 300, Seed = 2026)]
    [NetworkConditions(LatencyMs = 150, JitterMs = 20, PacketLoss = 0.05f, ReorderChance = 0.05f)]
    public void MultiplayerFixture_TwoClientsConvergeUnder150MsLatencyAnd5PercentPacketLoss()
    {
        var conditions = new NetConditionerOptions
        {
            LatencyMs = 150f,
            JitterMs = 20f,
            PacketLoss = 0.05f,
            ReorderChance = 0.05f,
            Seed = 2026,
        };

        using var fixture = new MultiplayerGameTestFixture(
            clientCount: 2,
            testName: nameof(MultiplayerFixture_TwoClientsConvergeUnder150MsLatencyAnd5PercentPacketLoss),
            seed: 2026,
            serverToClientConditions: conditions,
            clientToServerConditions: conditions,
            configureRegistry: registry => registry.Register(new DoorStateSerializer()));

        Entity serverDoor = fixture.ServerWorld.Spawn("VaultDoor");
        var initialPos = new Vector3(10f, 2f, -4f);
        fixture.ServerWorld.Table<NetTransform3D>().Set(serverDoor.Id, new NetTransform3D(initialPos, Quaternion.Identity));
        fixture.ServerWorld.Table<DoorState>().Set(serverDoor.Id, new DoorState { IsOpen = 0, KeyCode = 77 });
        NetEntityId doorNetId = fixture.ServerReplication.Replicate(serverDoor.Id);

        // Wait for both clients to receive the initial replicated spawn under 150 ms latency + 5% loss.
        fixture.SucceedWhen(
            () => fixture.Clients[0].TryFindLocalEntity(doorNetId, out _) &&
                  fixture.Clients[1].TryFindLocalEntity(doorNetId, out _),
            timeoutTicks: 240,
            message: "Both clients should spawn the replicated VaultDoor.");

        // Mutate both NetTransform3D and custom DoorState on the authoritative server.
        var targetPos = new Vector3(24.5f, 2f, 8.25f);
        fixture.ServerWorld.Table<NetTransform3D>().Set(serverDoor.Id, new NetTransform3D(targetPos, Quaternion.Identity));
        fixture.ServerWorld.Table<DoorState>().Set(serverDoor.Id, new DoorState { IsOpen = 1, KeyCode = 99 });

        fixture.SucceedWhen(() =>
        {
            for (int i = 0; i < fixture.Clients.Count; i++)
            {
                MultiplayerClientHandle client = fixture.Clients[i];
                if (!client.TryFindLocalEntity(doorNetId, out EntityId localId))
                {
                    return false;
                }

                Vector3 pos = client.GetPosition(localId);
                if (Vector3.Distance(pos, targetPos) > 0.05f)
                {
                    return false;
                }

                ComponentTable<DoorState> doors = client.World.Table<DoorState>();
                if (!doors.Has(localId))
                {
                    return false;
                }

                DoorState state = doors.GetRef(localId);
                if (state.IsOpen != 1 || state.KeyCode != 99)
                {
                    return false;
                }
            }

            return true;
        }, timeoutTicks: 300, message: "Client 0 and Client 1 should both converge on mutated NetTransform3D and DoorState.");
    }

    [Fact]
    public void FailureReplayArtifact_RoundTripsAotJson_AndJUnitWriterEmitsValidXml()
    {
        using var fixture = new WorldGameTestFixture(testName: "DeliberateTimeoutFailureTest", seed: 9001);

        InputActionMap map = fixture.Input.CreateActionMap("TestMap");
        map.AddButton("Jump", InputBinding.FromKey(KeyCode.Space));
        map.AddAxis2D("Aim");
        fixture.Input.PushContext("TestMap");

        fixture.Spawn("Hero", new Transform(new Vector3(1.5f, 2.5f, -3.5f), Quaternion.Identity, Vector3.One));
        fixture.Context.PressAction("Jump");
        fixture.Context.SetAxis2D("Aim", new Vector2(0.5f, -0.25f));
        fixture.Context.PressKey(KeyCode.W, durationTicks: 2);
        fixture.Context.RecordEvent("Checkpoint", "Before deliberate timeout");

        GameTestFailureException ex = Assert.Throws<GameTestFailureException>(() =>
            fixture.SucceedWhen(() => false, timeoutTicks: 5, message: "Expected deliberate timeout"));

        Assert.Equal("DeliberateTimeoutFailureTest", ex.TestName);
        Assert.Equal(5, ex.FailedAtTick);
        Assert.Contains("Expected deliberate timeout", ex.FailureReason, StringComparison.Ordinal);
        Assert.NotNull(ex.ReplayArtifact);

        string json = GameTestReplaySerializer.Serialize(ex.ReplayArtifact!);
        GameTestReplayArtifact roundTripped = GameTestReplaySerializer.Deserialize(json);

        Assert.Equal("DeliberateTimeoutFailureTest", roundTripped.TestName);
        Assert.Equal(9001, roundTripped.Seed);
        Assert.False(roundTripped.Passed);
        Assert.Equal(5, roundTripped.TotalTicks);
        Assert.Contains("Expected deliberate timeout", roundTripped.FailureMessage, StringComparison.Ordinal);
        Assert.Contains(roundTripped.Timeline, e => e.Category == "Checkpoint" && e.Message == "Before deliberate timeout");
        Assert.Contains(roundTripped.Timeline, e => e.Category == "Failure");
        Assert.Equal(3, roundTripped.Inputs.Count);
        Assert.Contains(roundTripped.EntitySnapshots, s => s.HostRole == "Local" && s.EntityName == "Hero" && s.X == 1.5f && s.Y == 2.5f && s.Z == -3.5f);

        // Verify MultiplayerGameTestFixture also captures Server + Client snapshots on timeout failure.
        using var mpFixture = new MultiplayerGameTestFixture(clientCount: 2, testName: "MpFailureSnapshotTest");
        Entity mpEntity = mpFixture.ServerWorld.Spawn("Crate");
        mpFixture.ServerWorld.Table<NetTransform3D>().Set(mpEntity.Id, new NetTransform3D(new Vector3(4f, 0f, 0f), Quaternion.Identity));
        mpFixture.ServerReplication.Replicate(mpEntity.Id);
        mpFixture.AdvanceTicks(5);

        GameTestFailureException mpEx = Assert.Throws<GameTestFailureException>(() =>
            mpFixture.SucceedWhen(() => false, timeoutTicks: 2, message: "Forced MP divergence"));

        Assert.NotNull(mpEx.ReplayArtifact);
        Assert.Contains(mpEx.ReplayArtifact!.EntitySnapshots, s => s.HostRole == "Server");
        Assert.Contains(mpEx.ReplayArtifact.EntitySnapshots, s => s.HostRole == "Client0");
        Assert.Contains(mpEx.ReplayArtifact.EntitySnapshots, s => s.HostRole == "Client1");

        // Verify JUnit XML generation.
        var results = new List<GameTestResult>
        {
            new("PassingGameplayTest", passed: true, ticksExecuted: 42, elapsedMilliseconds: 12.5),
            new(ex.TestName, passed: false, ticksExecuted: ex.FailedAtTick, elapsedMilliseconds: 3.2, failureMessage: ex.FailureReason, replay: ex.ReplayArtifact),
        };

        string xml = GameTestJUnitWriter.WriteToString(results, suiteName: "Aibou.GameTest.Suite");
        XDocument doc = XDocument.Parse(xml);
        XElement? suite = doc.Root;
        Assert.NotNull(suite);
        Assert.Equal("testsuite", suite!.Name.LocalName);
        Assert.Equal("Aibou.GameTest.Suite", suite.Attribute("name")?.Value);
        Assert.Equal("2", suite.Attribute("tests")?.Value);
        Assert.Equal("1", suite.Attribute("failures")?.Value);

        List<XElement> cases = suite.Elements("testcase").ToList();
        Assert.Equal(2, cases.Count);
        Assert.Empty(cases[0].Elements("failure"));

        XElement? failureElem = cases[1].Element("failure");
        Assert.NotNull(failureElem);
        Assert.Equal(nameof(GameTestFailureException), failureElem!.Attribute("type")?.Value);
        Assert.Contains("Expected deliberate timeout", failureElem.Attribute("message")?.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void GameTestContext_AssertAlwaysAndAssertNever_EnforceTemporalInvariants()
    {
        var context = new GameTestContext("InvariantTest");
        int counter = 0;
        context.OnTick += _ => counter++;

        context.AssertAlways(() => counter >= 0, forTicks: 10);
        context.AssertNever(() => counter > 20, forTicks: 5);

        Assert.Equal(15, context.CurrentTick);
        Assert.Throws<GameTestFailureException>(() => context.AssertNever(() => counter >= 18, forTicks: 10, message: "Counter exceeded 18"));
    }

    private sealed class CombatSystem(
        InputManager input,
        InputActionId moveId,
        InputActionId attackId,
        EntityId playerId,
        EntityId enemyId) : IWorldSystem
    {
        public string Name => nameof(CombatSystem);
        public TickPhase Phase => TickPhase.FixedPhysics;

        public void Execute(EntityWorld world, float deltaTime)
        {
            if (!world.IsAlive(playerId))
            {
                return;
            }

            if (input.IsDown(moveId))
            {
                ref Vector3 pos = ref world.Transforms.GetPositionRef(playerId.SlotIndex);
                pos.X += 6.0f * deltaTime;
                world.Transforms.MarkDirty(playerId.SlotIndex);
            }

            if (input.WasPressed(attackId) && world.IsAlive(enemyId))
            {
                Vector3 playerPos = world.Transforms.GetPositionRef(playerId.SlotIndex);
                Vector3 enemyPos = world.Transforms.GetPositionRef(enemyId.SlotIndex);
                if (Vector3.Distance(playerPos, enemyPos) <= 1.0f)
                {
                    world.Despawn(enemyId);
                }
            }
        }
    }

    private sealed class GateSignalWatcherSystem(EntityId gateId, SignalId openSignalId) : IWorldSystem
    {
        public string Name => nameof(GateSignalWatcherSystem);
        public TickPhase Phase => TickPhase.FixedPhysics;
        public bool Opened { get; private set; }
        public float LastValue { get; private set; }

        public void Execute(EntityWorld world, float deltaTime)
        {
            ReadOnlySpan<Signal> delivered = world.Signals.Delivered;
            for (int i = 0; i < delivered.Length; i++)
            {
                ref readonly Signal sig = ref delivered[i];
                if (sig.Target == gateId && sig.Id == openSignalId)
                {
                    Opened = true;
                    LastValue = sig.Value;
                }
            }
        }
    }

    private struct DoorState
    {
        public byte IsOpen;
        public int KeyCode;
    }

    private sealed class DoorStateSerializer : INetComponentSerializer<DoorState>
    {
        public string TypeName => "GameTest.DoorState";
        public int FieldCount => 2;

        public void Quantize(in DoorState source, out DoorState quantized) => quantized = source;

        public ulong ComputeChangeMask(in DoorState current, in DoorState baseline)
        {
            ulong mask = 0;
            if (current.IsOpen != baseline.IsOpen)
            {
                mask |= 1UL << 0;
            }

            if (current.KeyCode != baseline.KeyCode)
            {
                mask |= 1UL << 1;
            }

            return mask;
        }

        public void WriteDelta(ref NetBitWriter writer, in DoorState current, in DoorState baseline, ulong changeMask)
        {
            ulong masked = changeMask & 0b11UL;
            writer.WriteBits(masked, 2);
            if ((masked & (1UL << 0)) != 0)
            {
                writer.WriteBool(current.IsOpen != 0);
            }

            if ((masked & (1UL << 1)) != 0)
            {
                writer.WriteBits(unchecked((uint)current.KeyCode), 32);
            }
        }

        public bool TryReadDelta(ref NetBitReader reader, in DoorState baseline, out DoorState result)
        {
            result = baseline;
            if (!reader.TryReadBits(2, out ulong mask))
            {
                return false;
            }

            if ((mask & (1UL << 0)) != 0)
            {
                if (!reader.TryReadBool(out bool isOpen))
                {
                    return false;
                }

                result.IsOpen = isOpen ? (byte)1 : (byte)0;
            }

            if ((mask & (1UL << 1)) != 0)
            {
                if (!reader.TryReadBits(32, out ulong rawKey))
                {
                    return false;
                }

                result.KeyCode = unchecked((int)(uint)rawKey);
            }

            return true;
        }
    }
}
