using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Aibou.Platform;
using Aibou.Platform.Web;
using Aibou.Rendering;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;
using Aibou.World.Systems;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GameplayErgonomicsTests
{
    private sealed class ButtonActor : Actor
    {
        public static readonly SignalId Pressed = SignalId.From("Pressed");
        public void Press() => World.Signals.Emit(new Signal(Entity.Id, EntityId.Invalid, Pressed, 1f));
    }

    private sealed class DoorActor : Actor
    {
        public int SignalCount;
        public float LastValue;
        public SignalId LastId;
        public int FixedTicks;

        public override void OnSignal(in Signal signal)
        {
            SignalCount++;
            LastId = signal.Id;
            LastValue = signal.Value;
        }

        public override void OnFixedTick(float fixedDeltaTime) => FixedTicks++;
    }

    private sealed class ResetMidTickSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PostPhysics;
        public SystemAccessDescriptor Access { get; } = new();
        public bool UseDeferred { get; init; }

        public void Execute(EntityWorld world, float deltaTime)
        {
            if (UseDeferred)
            {
                world.RequestReset();
            }
            else
            {
                world.Reset();
            }
        }
    }

    private sealed class CounterScene : IGameScene
    {
        public string Name => "Counter";
        public bool BlocksUpdateBelow => false;
        public int FixedUpdates;
        public void OnEnter(IAibouServiceProvider services) { }
        public void OnExit() { }
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Required no-op callback implementation for IGameScene.")]
        public void OnPause() { }
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Required no-op callback implementation for IGameScene.")]
        public void OnResume() { }
        public void OnUpdate(float deltaTimeSeconds) { }
        public void OnFixedUpdate(float fixedDeltaTimeSeconds) => FixedUpdates++;
    }

    private struct DummyTag
    {
        public int Value;
    }

    private static IAibouHost CreateInitializedHost(SimulationClock? clock = null)
    {
        var builder = new AibouHostBuilder();
        if (clock is not null)
        {
            builder.AddSingleton(clock);
        }

        builder.AddSubsystem(_ => new EntityWorld());
        IAibouHost host = builder.Build();
        host.Start();
        return host;
    }

    [Fact]
    public void FirstPersonCamera_ParentedYawPitch_ProducesExpectedViewMatrix()
    {
        using var host = CreateInitializedHost();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var scene = new RenderScene();
        world.AddSystem(new RenderSyncSystem(scene));

        // Player root at (1, 2, 3) rotated 90 degrees yaw (+Y), child head at (0, 1.6, 0) pitched -30 degrees (+X).
        var body = world.Spawn("Player", new Transform(new Vector3(1f, 2f, 3f), Quaternion.Identity, Vector3.One));
        float yaw = MathF.PI * 0.5f;
        body.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);

        var head = world.Spawn("Head", new Transform(new Vector3(0f, 1.6f, 0f), Quaternion.Identity, Vector3.One));
        float pitch = -MathF.PI / 6f;
        head.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
        head.SetParent(body);
        head.Set(CameraData.CreateFirstPerson(MathF.PI / 3f, near: 0.05f, far: 250f));

        host.Tick(1f / 60f);

        Matrix4x4 worldMatrix = head.WorldMatrix;
        Vector3 expectedPos = worldMatrix.Translation;
        Vector3 expectedForward = Vector3.Normalize(Vector3.TransformNormal(-Vector3.UnitZ, worldMatrix));
        Vector3 expectedUp = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, worldMatrix));
        Matrix4x4 expectedView = Matrix4x4.CreateLookAt(expectedPos, expectedPos + expectedForward, expectedUp);

        Assert.True(Vector3.Distance(expectedPos, scene.Camera.Position) < 1e-4f);
        Assert.Equal(0.05f, scene.Camera.NearPlane, 4);
        Assert.Equal(250f, scene.Camera.FarPlane, 3);
        Assert.True(Vector3.Distance(expectedForward, Vector3.Normalize(scene.Camera.Target - scene.Camera.Position)) < 1e-4f);

        scene.Camera.UpdateMatrices(frameIndex: 1, enableJitter: false);
        Matrix4x4 actualView = scene.Camera.ViewMatrix;
        Assert.True(MathF.Abs(actualView.M11 - expectedView.M11) < 1e-4f);
        Assert.True(MathF.Abs(actualView.M22 - expectedView.M22) < 1e-4f);
        Assert.True(MathF.Abs(actualView.M33 - expectedView.M33) < 1e-4f);
        Assert.True(MathF.Abs(actualView.M41 - expectedView.M41) < 1e-4f);
        Assert.True(MathF.Abs(actualView.M42 - expectedView.M42) < 1e-4f);
        Assert.True(MathF.Abs(actualView.M43 - expectedView.M43) < 1e-4f);
    }

    [Fact]
    public void SignalBus_ButtonToDoor_Delay_And_DespawnSilentDrop()
    {
        using var host = CreateInitializedHost();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var btn = world.SpawnActor<ButtonActor>("Button");
        var door = world.SpawnActor<DoorActor>("Door");

        Assert.True(world.TryGetActor(door.Entity.Id, out var resolvedDoor));
        Assert.Same(door, resolvedDoor);
        Assert.Equal(btn.Entity.Id, world.FindByName("Button").Id);

        var openDoor = SignalId.From("Open");
        world.Signals.Connect(btn.Entity.Id, ButtonActor.Pressed, door.Entity.Id, openDoor);

        // Emit on frame 1 -> delivered on frame 2.
        btn.Press();
        Assert.Equal(0, door.SignalCount);
        host.Tick(1f / 60f);
        Assert.Equal(1, door.SignalCount);
        Assert.Equal(openDoor, door.LastId);
        Assert.Equal(1f, door.LastValue);

        // Delayed connection: 0.1s delay (scheduled on tick 1, fires after >= 0.1s elapsed).
        var delayedSig = SignalId.From("DelayedTrigger");
        var delayedIn = SignalId.From("DelayedOpen");
        world.Signals.Connect(btn.Entity.Id, delayedSig, door.Entity.Id, delayedIn, delaySeconds: 0.1f);
        world.Signals.Emit(new Signal(btn.Entity.Id, EntityId.Invalid, delayedSig, 42f));
        host.Tick(0.05f); // schedules delayed signal (remaining = 0.10s)
        Assert.Equal(1, door.SignalCount);
        host.Tick(0.05f); // remaining = 0.05s
        Assert.Equal(1, door.SignalCount);
        host.Tick(0.06f); // remaining <= 0 -> delivered!
        Assert.Equal(2, door.SignalCount);
        Assert.Equal(delayedIn, door.LastId);
        Assert.Equal(42f, door.LastValue);

        // Despawn target -> direct signals dropped silently.
        world.Despawn(door.Entity.Id);
        host.Tick(1f / 60f);
        Assert.False(world.TryGetActor(door.Entity.Id, out Actor? _unusedActor));

        world.Signals.Emit(new Signal(btn.Entity.Id, door.Entity.Id, SignalId.From("AfterDespawn"), 7f));
        host.Tick(1f / 60f);
        Assert.Equal(2, door.SignalCount);
    }

    [Fact]
    public void SignalBus_SteadyState_ZeroAllocations()
    {
        using var host = CreateInitializedHost();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var btn = world.SpawnActor<ButtonActor>("Btn");
        var door = world.SpawnActor<DoorActor>("Door");
        world.Signals.Connect(btn.Entity.Id, ButtonActor.Pressed, door.Entity.Id, ButtonActor.Pressed);
        var sig = new Signal(btn.Entity.Id, EntityId.Invalid, ButtonActor.Pressed, 1f);

        AllocationGate.AssertZeroAllocation(() =>
        {
            world.Signals.Emit(in sig);
            host.Tick(1f / 60f);
        });

        Assert.True(door.SignalCount >= 400);
    }

    [Fact]
    public void SimulationClock_SingleAccumulator_InterleavesSceneStackAndWorld()
    {
        var simClock = new SimulationClock
        {
            FixedDeltaTime = 0.02f,
            MaxDeltaTime = 0.061f
        };
        var gameClock = new GameClock(simClock);
        var lifecycle = new AppLifecycle();
        var builder = new AibouHostBuilder();
        builder.AddSingleton(simClock);
        builder.AddSingleton(gameClock);
        builder.AddSingleton<IAppLifecycle>(lifecycle);
        builder.AddSubsystem(_ => new SceneStack(gameClock, lifecycle));
        builder.AddSubsystem(_ => new EntityWorld());
        using var host = builder.Build();
        host.Start();
        var sceneStack = host.Services.GetRequiredService<SceneStack>();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var counterScene = new CounterScene();
        sceneStack.Push(counterScene);
        var door = world.SpawnActor<DoorActor>("Door");

        // Supply a 0.25s spike; clock clamps to 0.05s = exactly 3 fixed steps at 60 Hz.
        host.Tick(0.25f);

        Assert.Equal(3, counterScene.FixedUpdates);
        Assert.Equal(3, door.FixedTicks);
    }

    [Fact]
    public void WorldReset_ThrowsInsideTick_RequestResetDefers_And100ReloadsReturnToBaseline()
    {
        using (var host = CreateInitializedHost())
        {
            var world = host.Services.GetRequiredService<EntityWorld>();
            world.AddSystem(new ResetMidTickSystem { UseDeferred = false });
            Assert.Throws<InvalidOperationException>(() => host.Tick(1f / 60f));
        }

        using (var host2 = CreateInitializedHost())
        {
            var world2 = host2.Services.GetRequiredService<EntityWorld>();
            int resetCalls = 0;
            world2.OnReset += () => resetCalls++;
            world2.AddSystem(new ResetMidTickSystem { UseDeferred = true });
            world2.Spawn("Temp");
            host2.Tick(1f / 60f);
            Assert.Equal(1, resetCalls);
            Assert.Equal(0, world2.EntityCount);
        }

        // 100 reloads verify clean baseline counts and Removed hook firing.
        using (var host3 = CreateInitializedHost())
        {
            var reloadWorld = host3.Services.GetRequiredService<EntityWorld>();
            int removedCount = 0;
            var table = reloadWorld.Table<DummyTag>();
            table.Removed = (EntityId _, ref DummyTag _) => removedCount++;

            // Overwriting an existing component via Set must NOT fire Removed.
            var probe = reloadWorld.Spawn("Probe");
            probe.Set(new DummyTag { Value = 1 });
            probe.Set(new DummyTag { Value = 2 });
            Assert.Equal(0, removedCount);
            reloadWorld.Reset();
            Assert.Equal(1, removedCount);

            for (int i = 0; i < 100; i++)
            {
                for (int j = 0; j < 10; j++)
                {
                    var e = reloadWorld.Spawn($"E_{j}");
                    e.Set(new DummyTag { Value = j });
                }
                host3.Tick(1f / 60f);
                reloadWorld.Reset();
                Assert.Equal(0, reloadWorld.EntityCount);
                Assert.Equal(0, reloadWorld.Table<DummyTag>().Count);
            }

            Assert.Equal(1 + 100 * 10, removedCount);
        }
    }

    [Fact]
    public void WebPlatform_MouseCapture_Buttons_And_FocusLoss()
    {
        var webInput = new WebInputState();
        using var webWindow = new WebCanvasWindow(new WindowOptions { Title = "WebTest", Width = 1280, Height = 720 }, webInput);

        webWindow.CursorMode = CursorMode.Captured;
        webWindow.NotifyPointerLockChanged(true);
        Assert.True(webWindow.IsCursorCaptured);

        webInput.OnDomPointerMove(500f, 300f, movementX: 8f, movementY: -4f);
        webInput.OnDomPointerButton(MouseButton.Left, true);
        webWindow.PumpEvents();

        Assert.Equal(new Vector2(8f, -4f), webInput.MouseDelta);
        Assert.True(webInput.IsMouseButtonDown(MouseButton.Left));

        webInput.OnDomPointerButton(MouseButton.Left, false);
        Assert.True(webInput.WasMouseButtonReleased(MouseButton.Left));

        // Focus loss releases capture and clears held buttons.
        webInput.OnDomPointerButton(MouseButton.Left, true);
        webWindow.NotifyFocusChanged(false);
        Assert.False(webWindow.HasFocus);
        Assert.False(webWindow.IsCursorCaptured);
        Assert.False(webInput.IsMouseButtonDown(MouseButton.Left));
    }
}
