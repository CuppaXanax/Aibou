using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Levels;
using Aibou.Physics;
using Aibou.Plugin.Box2D;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rendering.Sprites;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.UnitTests;
using Aibou.World;
using Aibou.World.Components;
using MemoryPack;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed partial class DimensionAgnostic2DAcceptanceTests
{
    [MemoryPackable]
    private sealed partial class LegacyLevelEntityDescV1
    {
        public string Id { get; set; } = string.Empty;
        public string? Name { get; set; }
        public string? Parent { get; set; }
        public LevelTransformDesc? Transform { get; set; }
        public string? Model { get; set; }
        public LevelColliderDesc? Collider { get; set; }
        public LevelComponentDesc[]? Components { get; set; }
    }

    [MemoryPackable]
    private sealed partial class LegacyLevelDocumentV1
    {
        public int Version { get; set; } = 1;
        public string Name { get; set; } = string.Empty;
        public LegacyLevelEntityDescV1[] Entities { get; set; } = [];
        public LevelConnectionDesc[] Connections { get; set; } = [];
    }

    private sealed class ZeroAllocStubPhysics2D : IPhysicsWorld2D
    {
        private readonly Vector2[] _positions = new Vector2[16];
        private readonly float[] _angles = new float[16];
        private readonly ulong[] _userData = new ulong[16];
        private int _count;
        private int _tickCounter;
        private bool _pendingTrigger;

        public int BodyCount => _count;
        public Vector2 Gravity { get; set; }

        public PhysicsBodyHandle CreateBody(in RigidBody2DDesc desc)
        {
            int idx = ++_count;
            _positions[idx] = desc.Position;
            _angles[idx] = 0f;
            _userData[idx] = desc.UserData;
            return new PhysicsBodyHandle((ulong)idx);
        }

        public void DestroyBody(PhysicsBodyHandle handle) => _count = Math.Max(0, _count - 1);
        public Vector2 GetPosition(PhysicsBodyHandle handle) => _positions[(int)handle.Value];
        public float GetAngle(PhysicsBodyHandle handle) => _angles[(int)handle.Value];
        public void SetTransform(PhysicsBodyHandle handle, Vector2 position, float angle)
        {
            _positions[(int)handle.Value] = position;
            _angles[(int)handle.Value] = angle;
        }
        public void MoveKinematic(PhysicsBodyHandle handle, Vector2 targetPosition, float targetAngle, float deltaTime)
        {
            _positions[(int)handle.Value] = targetPosition;
            _angles[(int)handle.Value] = targetAngle;
        }
        public Vector2 GetLinearVelocity(PhysicsBodyHandle handle) => Vector2.Zero;
        public void SetLinearVelocity(PhysicsBodyHandle handle, Vector2 velocity) { }
        public void ApplyImpulse(PhysicsBodyHandle handle, Vector2 impulse) { }
        public ulong GetUserData(PhysicsBodyHandle handle) => _userData[(int)handle.Value];
        public bool TryRaycast(Vector2 origin, Vector2 direction, float maxDistance, out RaycastHit2D hit)
        {
            hit = default;
            return false;
        }
        public bool TryDequeueContactEvent(out ContactEvent2D evt)
        {
            if (_pendingTrigger)
            {
                _pendingTrigger = false;
                evt = new ContactEvent2D(new PhysicsBodyHandle(1), new PhysicsBodyHandle(2), ContactEventType.Added, IsSensor: true);
                return true;
            }
            evt = default;
            return false;
        }
        public void DrainContactEvents() => _pendingTrigger = false;
        public void Step(float deltaTimeSeconds)
        {
            _tickCounter++;
            if ((_tickCounter & 7) == 0)
            {
                _pendingTrigger = true;
            }

            _positions[2] = new Vector2(MathF.Sin(_tickCounter * 0.05f), 0f);
        }
        public void ShiftOrigin(Vector2 localShiftDelta)
        {
            for (int i = 0; i < _positions.Length; i++)
            {
                _positions[i] += localShiftDelta;
            }
        }
        public void Dispose() { }
    }
    private sealed class MemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _assets = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "Memory2D";
        public void Add(string uri, byte[] bytes) => _assets[uri] = bytes;
        public bool CanHandle(string uri) => _assets.ContainsKey(uri);

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_assets.TryGetValue(uri, out byte[]? bytes))
            {
                throw new FileNotFoundException($"Missing in-memory asset '{uri}'.");
            }

            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }
    }

    private struct CardData
    {
        public int Suit;
        public int Rank;
        public int Score;
    }

    private sealed class CardScoringSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Write<CardData>();

        public void Execute(EntityWorld world, float deltaTime)
        {
            var table = world.Table<CardData>();
            Span<CardData> cards = table.Values;
            for (int i = 0; i < cards.Length; i++)
            {
                cards[i].Score += cards[i].Rank;
            }
        }
    }

    [Fact]
    public void EntityWorld_Default_IsSpace3D()
    {
        using var world = new EntityWorld();
        Assert.Equal(WorldSpace.Space3D, world.Space);
        Assert.True(world.HasTransforms3D);
        Assert.False(world.HasTransforms2D);

        Entity e = world.Spawn("E", new Transform(new Vector3(1, 2, 3), Quaternion.Identity, Vector3.One));
        // W5 fix: WorldMatrix is immediately valid without throwing even before Propagate is called
        Matrix4x4 mat = world.Transforms.GetWorldMatrix(e.Id.SlotIndex);
        Assert.Equal(new Vector3(1, 2, 3), mat.Translation);
        Assert.Throws<InvalidOperationException>(() => _ = world.Transforms2D);
    }

    [Fact]
    public void NonSpatialWorld_CardGame()
    {
        using var host = new AibouHostBuilder()
            .AddWorldNonSpatial()
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();

        Assert.Equal(WorldSpace.None, world.Space);
        Assert.False(world.HasTransforms3D);
        Assert.False(world.HasTransforms2D);
        Assert.Throws<InvalidOperationException>(() => _ = world.Transforms);
        Assert.Throws<InvalidOperationException>(() => _ = world.Transforms2D);

        world.AddSystem(new CardScoringSystem());

        Entity ace = world.Spawn();
        ace.Set(new CardData { Suit = 0, Rank = 11 });
        Entity ten = world.Spawn();
        ten.Set(new CardData { Suit = 1, Rank = 10 });

        Assert.Throws<InvalidOperationException>(() => _ = ace.Position);
        Assert.Throws<InvalidOperationException>(() => _ = ace.Position2D);

        SignalId drawSig = SignalId.From("CardDraw");
        world.Signals.Connect(ace.Id, drawSig, ten.Id, drawSig);
        world.Signals.Emit(new Signal(ace.Id, EntityId.Invalid, drawSig, 1f));

        for (int i = 0; i < 5; i++)
        {
            host.Tick(1.0 / 60.0);
        }

        Assert.Equal(55, ace.GetRef<CardData>().Score);
        Assert.Equal(50, ten.GetRef<CardData>().Score);

        // Spawn and despawn 10,000 non-spatial entities with components and signals
        var spawned = new EntityId[10_000];
        for (int i = 0; i < spawned.Length; i++)
        {
            Entity e = world.Spawn();
            e.Set(new CardData { Suit = i & 3, Rank = 1 });
            spawned[i] = e.Id;
        }
        host.Tick(1.0 / 60.0);
        Assert.Equal(10_002, world.Table<CardData>().Count);

        for (int i = 0; i < spawned.Length; i++)
        {
            world.Despawn(spawned[i]);
        }
        host.Tick(1.0 / 60.0);
        Assert.Equal(2, world.Table<CardData>().Count);
    }

    [Fact]
    public void Despawn_DestroysBox2DBody()
    {
        using var physics2D = new Box2DPhysicsWorld2D(new Vector2(0f, -9.81f));
        using var host = new AibouHostBuilder()
            .AddWorld2D()
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.UsePhysics2D(physics2D);

        Entity box = world.Spawn("Box", new Transform2D(new Vector2(0f, 5f)));
        box.AddRigidBody2D(new RigidBody2DDesc(
            ColliderShape2D.Box(new Vector2(0.5f, 0.5f)),
            BodyMotionType.Dynamic,
            Vector2.Zero));
        Assert.Equal(1, physics2D.BodyCount);

        world.Despawn(box.Id);
        host.Tick(1.0 / 60.0);
        Assert.Equal(0, physics2D.BodyCount);
    }

    [Fact]
    public void Reset_DrainsBox2DEvents()
    {
        using var physics2D = new Box2DPhysicsWorld2D(Vector2.Zero);
        using var host = new AibouHostBuilder()
            .AddWorld2D()
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.UsePhysics2D(physics2D);

        Entity sensor = world.Spawn("Sensor", new Transform2D(Vector2.Zero));
        sensor.AddRigidBody2D(new RigidBody2DDesc(
            ColliderShape2D.Box(new Vector2(1f, 1f)),
            BodyMotionType.Static,
            Vector2.Zero,
            IsSensor: true));

        Entity ball = world.Spawn("Ball", new Transform2D(Vector2.Zero));
        ball.AddRigidBody2D(new RigidBody2DDesc(
            ColliderShape2D.Circle(0.5f),
            BodyMotionType.Dynamic,
            Vector2.Zero));

        physics2D.Step(1f / 60f);

        world.Reset();
        Assert.Equal(0, physics2D.BodyCount);
        Assert.False(physics2D.TryDequeueContactEvent(out _));
    }

    [Fact]
    public async Task LegacyLevelV1Binary_StillLoads()
    {
        // Serialize a genuine pre-Phase-1 v1 LevelDocument where LevelEntityDesc had 7 MemoryPack members
        // (Id, Name, Parent, Transform, Model, Collider, Components) — no Transform2D or Collider2D fields.
        var v1Doc = new LegacyLevelDocumentV1
        {
            Name = "LegacyV1",
            Entities =
            [
                new LegacyLevelEntityDescV1
                {
                    Id = "legacy_cube",
                    Name = "LegacyCube",
                    Transform = new LevelTransformDesc { Position = new Vector3(1f, 2f, 3f), Scale = Vector3.One }
                }
            ]
        };

        byte[] v1Binary = MemoryPackSerializer.Serialize(v1Doc);
        // Verify the v1 payload actually encodes a 7-member entity header (not Phase 1's 9-member header)
        byte[] v2Binary = LevelLoader.Serialize(new LevelDocument
        {
            Name = "LegacyV1",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "legacy_cube",
                    Name = "LegacyCube",
                    Transform = new LevelTransformDesc { Position = new Vector3(1f, 2f, 3f), Scale = Vector3.One }
                }
            ]
        });
        Assert.True(v1Binary.Length < v2Binary.Length, "Genuine v1 7-member payload must be shorter than 9-member Phase 1 payload.");

        LevelDocument roundTripped = MemoryPackSerializer.Deserialize<LevelDocument>(v1Binary)!;

        Assert.Single(roundTripped.Entities);
        Assert.Null(roundTripped.Entities[0].Transform2D);
        Assert.Null(roundTripped.Entities[0].Collider2D);
        Assert.NotNull(roundTripped.Entities[0].Transform);
        Assert.Equal(new Vector3(1f, 2f, 3f), roundTripped.Entities[0].Transform!.Position);

        using var host = new AibouHostBuilder().AddWorld().Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var provider = new MemoryContentProvider();
        provider.Add("levels/legacy.aiboulvl", v1Binary);
        var loader = new LevelLoader(provider);
        LevelInstance instance = await loader.LoadAsync(world, "levels/legacy.aiboulvl");

        Assert.True(instance.TryGetEntity("legacy_cube", out EntityId cubeId));
        Entity cube = world.FindByName("LegacyCube");
        Assert.Equal(cubeId, cube.Id);
        Assert.Equal(new Vector3(1f, 2f, 3f), cube.Position);
    }

    [Fact]
    public async Task Platformer2D_LevelDocument_Transform2D_Collider2D_RoundTrip()
    {
        var doc = new LevelDocument
        {
            Name = "Platformer2D",
            Entities =
            [
                new LevelEntityDesc
                {
                    Id = "ground",
                    Name = "Ground",
                    Transform2D = new LevelTransform2DDesc { Position = new Vector2(0f, -2f), Scale = Vector2.One },
                    Collider2D = new LevelCollider2DDesc { Kind = "box", Extents = new Vector2(10f, 0.5f), Motion = "static" }
                },
                new LevelEntityDesc
                {
                    Id = "player",
                    Name = "Player",
                    Transform2D = new LevelTransform2DDesc { Position = new Vector2(0f, 3f), Scale = Vector2.One },
                    Collider2D = new LevelCollider2DDesc { Kind = "box", Extents = new Vector2(0.5f, 0.5f), Motion = "dynamic", FixedRotation = true }
                },
                new LevelEntityDesc
                {
                    Id = "player_hat",
                    Name = "PlayerHat",
                    Parent = "player",
                    Transform2D = new LevelTransform2DDesc { Position = new Vector2(0f, 0.75f), Scale = Vector2.One }
                },
                new LevelEntityDesc
                {
                    Id = "coin_sensor",
                    Name = "CoinSensor",
                    Transform2D = new LevelTransform2DDesc { Position = new Vector2(0f, 1f), Scale = Vector2.One },
                    Collider2D = new LevelCollider2DDesc { Kind = "circle", Extents = new Vector2(0.6f, 0f), Motion = "static", Sensor = true }
                }
            ]
        };

        byte[] binary = LevelLoader.Serialize(doc);
        LevelDocument loaded = MemoryPackSerializer.Deserialize<LevelDocument>(binary)!;

        Assert.Equal(4, loaded.Entities.Length);
        Assert.NotNull(loaded.Entities[1].Transform2D);
        Assert.NotNull(loaded.Entities[1].Collider2D);
        Assert.True(loaded.Entities[3].Collider2D!.Sensor);

        using var physics2D = new Box2DPhysicsWorld2D(new Vector2(0f, -9.81f));
        using var host = new AibouHostBuilder().AddWorld2D().Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.UsePhysics2D(physics2D);

        var provider = new MemoryContentProvider();
        provider.Add("levels/platformer2d.aiboulvl", binary);
        var loader = new LevelLoader(provider)
            .AddPhysicsFeatures();
        LevelInstance instance = await loader.LoadAsync(world, "levels/platformer2d.aiboulvl");

        Assert.Equal(3, physics2D.BodyCount);
        Assert.True(instance.TryGetEntity("player", out EntityId playerId));
        Assert.True(instance.TryGetEntity("player_hat", out EntityId hatId));
        Assert.True(instance.TryGetEntity("coin_sensor", out EntityId coinSensorId));

        Entity player = world.FindByName("Player");
        Assert.Equal(playerId, player.Id);
        world.Signals.Connect(coinSensorId, Physics2DTriggerSystem.TriggerEnter, playerId, Physics2DTriggerSystem.TriggerEnter);

        int triggerEnters = 0;
        for (int i = 0; i < 90; i++)
        {
            host.Tick(1.0 / 60.0);
            var delivered = world.Signals.Delivered;
            for (int s = 0; s < delivered.Length; s++)
            {
                if (delivered[s].Id == Physics2DTriggerSystem.TriggerEnter)
                {
                    triggerEnters++;
                }
            }
        }

        // Player fell onto the static ground at y = -2 + 0.5 + 0.5 = -1.0 (passing through CoinSensor at y = 1.0)
        Assert.True(player.Position2D.Y < 0f && player.Position2D.Y > -1.6f,
            $"Expected player to settle on ground near y=-1, got y={player.Position2D.Y}");
        Assert.True(triggerEnters >= 1, $"Expected CoinSensor TriggerEnter, got {triggerEnters}");

        // Parent-child 2D world matrix propagation keeps hat 0.75 units above player
        world.PropagateSpatial();
        Matrix3x2 hatWorld = world.Transforms2D.GetWorldMatrix(hatId.SlotIndex);
        Assert.Equal(player.Position2D.Y + 0.75f, hatWorld.M32, 2);
    }

    [Fact]
    public void Pong2D_BareRenderGraph_SpriteBatchBox2DTransform2D_E2E()
    {
        const uint width = 256;
        const uint height = 144;
        var clearColor = new Color4(0.05f, 0.05f, 0.1f, 1f);

        using var physics2D = new Box2DPhysicsWorld2D(Vector2.Zero);
        using var host = new AibouHostBuilder()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
                o.ClearColor = clearColor;
                o.AddSprites();
            })
            .AddWorld2D()
            .AddWorldRendering()
            .Build();

        host.Start();

        var world = host.Services.GetRequiredService<EntityWorld>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();
        SpriteBatch spriteBatch = renderer.GetFeature<SpriteRendererFeature>()!.Batch;
        var rhi = host.Services.GetRequiredService<IRHIDevice>();

        Assert.False(world.HasTransforms3D);
        Assert.True(world.HasTransforms2D);
        Assert.False(renderer.Options.UseDefault3DPasses);
        Assert.Equal(2, renderer.RenderGraphPassesCount);
        Assert.Equal(2, renderer.RenderGraphPasses.Count);
        Assert.Contains(renderer.RenderGraphPasses, p => p is BackBufferClearPass);
        Assert.Contains(renderer.RenderGraphPasses, p => p is SpriteBatchPass);

        world.UsePhysics2D(physics2D);

        // Camera2D: 16 pixels per unit => 256x144 viewport spans [-8, 8] x [-4.5, 4.5]
        Entity cam = world.Spawn("Cam", Transform2D.Identity);
        cam.Set(Camera2D.CreatePrimary(pixelsPerUnit: 16f));

        // Top & bottom walls
        Entity topWall = world.Spawn("TopWall", new Transform2D(new Vector2(0f, 4f)));
        topWall.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Box(new Vector2(8f, 0.25f)), BodyMotionType.Static, Vector2.Zero, Friction: 0f, Restitution: 1f));
        topWall.Set(SpriteRenderer2D.CreateSolid(new Vector2(16f, 0.5f), Color4.White));

        Entity bottomWall = world.Spawn("BottomWall", new Transform2D(new Vector2(0f, -4f)));
        bottomWall.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Box(new Vector2(8f, 0.25f)), BodyMotionType.Static, Vector2.Zero, Friction: 0f, Restitution: 1f));
        bottomWall.Set(SpriteRenderer2D.CreateSolid(new Vector2(16f, 0.5f), Color4.White));

        // Left & right paddles (kinematic). Right paddle starts off-axis and moves into the ball's path via Position2D.
        Entity leftPaddle = world.Spawn("LeftPaddle", new Transform2D(new Vector2(-6.5f, 0f)));
        leftPaddle.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Box(new Vector2(0.25f, 1.5f)), BodyMotionType.Kinematic, Vector2.Zero, Friction: 0f, Restitution: 1f));
        leftPaddle.Set(SpriteRenderer2D.CreateSolid(new Vector2(0.5f, 3f), new Color4(0.2f, 0.9f, 1f, 1f)));

        Entity rightPaddle = world.Spawn("RightPaddle", new Transform2D(new Vector2(6.5f, 2.5f)));
        rightPaddle.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Box(new Vector2(0.25f, 1.5f)), BodyMotionType.Kinematic, Vector2.Zero, Friction: 0f, Restitution: 1f));
        rightPaddle.Set(SpriteRenderer2D.CreateSolid(new Vector2(0.5f, 3f), new Color4(1f, 0.3f, 0.5f, 1f)));

        // Center sensor strip so the ball crosses it repeatedly
        Entity midSensor = world.Spawn("MidSensor", new Transform2D(Vector2.Zero));
        midSensor.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Box(new Vector2(0.15f, 3.5f)), BodyMotionType.Static, Vector2.Zero, IsSensor: true));

        // Dynamic ball moving toward the right paddle
        Entity ball = world.Spawn("Ball", new Transform2D(new Vector2(-2f, 0f)));
        ref RigidBody2DData ballRb = ref ball.AddRigidBody2D(new RigidBody2DDesc(
            ColliderShape2D.Circle(0.35f),
            BodyMotionType.Dynamic,
            Vector2.Zero,
            Friction: 0f,
            Restitution: 1f,
            GravityScale: 0f,
            IsBullet: true));
        ball.Set(SpriteRenderer2D.CreateSolid(new Vector2(0.7f, 0.7f), new Color4(1f, 0.95f, 0.2f, 1f)));
        physics2D.SetLinearVelocity(ballRb.Body, new Vector2(8f, 1.5f));

        world.Signals.Connect(midSensor.Id, Physics2DTriggerSystem.TriggerEnter, ball.Id, Physics2DTriggerSystem.TriggerEnter);

        int goalTriggers = 0;
        bool bouncedOffRightPaddle = false;
        float prevVx = 8f;

        for (int i = 0; i < 600; i++)
        {
            // Drive kinematic paddles via ECS Position2D so Physics2DSyncSystem calls MoveKinematic before Step
            float targetY = Math.Clamp(ball.Position2D.Y, -2.2f, 2.2f);
            rightPaddle.Position2D = new Vector2(6.5f, targetY);
            leftPaddle.Position2D = new Vector2(-6.5f, targetY);

            host.Tick(1.0 / 60.0);

            float vx = physics2D.GetLinearVelocity(ballRb.Body).X;
            if (prevVx > 0f && vx < 0f && ball.Position2D.X > 4.5f)
            {
                bouncedOffRightPaddle = true;
            }
            prevVx = vx;

            var delivered = world.Signals.Delivered;
            for (int s = 0; s < delivered.Length; s++)
            {
                if (delivered[s].Id == Physics2DTriggerSystem.TriggerEnter)
                {
                    goalTriggers++;
                }
            }
        }

        Assert.Equal(5, spriteBatch.SpritesDrawnLastFrame);
        Assert.True(bouncedOffRightPaddle, "Expected dynamic ball to reflect off the moving kinematic right paddle.");
        Assert.True(goalTriggers >= 1, $"Expected center sensor TriggerEnter >= 1, got {goalTriggers}");

        // Verify backbuffer pixels contain rendered sprites (not just the dark clear color)
        byte[] rgba = new byte[width * height * 4];
        bool ok = rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint rw, out uint rh);
        Assert.True(ok);
        Assert.Equal(width, rw);
        Assert.Equal(height, rh);

        int brightPixels = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i] > 180 || rgba[i + 1] > 180 || rgba[i + 2] > 180)
            {
                brightPixels++;
            }
        }
        Assert.True(brightPixels > 200, $"Expected >200 bright sprite pixels in backbuffer, got {brightPixels}");
    }

    [Fact]
    public void SpriteBatch_Transform2D_Physics2DSystems_ZeroAllocationGate()
    {
        const uint width = 256;
        const uint height = 144;

        using var stubPhysics = new ZeroAllocStubPhysics2D();
        using var host = new AibouHostBuilder()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
                o.ClearColor = new Color4(0.05f, 0.05f, 0.1f, 1f);
                o.AddSprites();
            })
            .AddWorld2D()
            .AddWorldRendering()
            .Build();

        host.Start();

        var world = host.Services.GetRequiredService<EntityWorld>();
        SpriteBatch spriteBatch = host.Services.GetRequiredService<RendererSubsystem>()
            .GetFeature<SpriteRendererFeature>()!.Batch;
        world.UsePhysics2D(stubPhysics);

        Entity cam = world.Spawn("Cam", Transform2D.Identity);
        cam.Set(Camera2D.CreatePrimary(pixelsPerUnit: 16f));

        Entity paddle = world.Spawn("Paddle", new Transform2D(new Vector2(-2f, 0f)));
        paddle.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Box(new Vector2(0.5f, 1f)), BodyMotionType.Kinematic, Vector2.Zero));
        paddle.Set(SpriteRenderer2D.CreateSolid(new Vector2(1.5f, 1.5f), new Color4(0.2f, 0.9f, 1f, 1f)));

        Entity ball = world.Spawn("Ball", new Transform2D(new Vector2(2f, 0f)));
        ball.AddRigidBody2D(new RigidBody2DDesc(ColliderShape2D.Circle(0.5f), BodyMotionType.Dynamic, Vector2.Zero));
        ball.Set(SpriteRenderer2D.CreateSolid(new Vector2(1.5f, 1.5f), new Color4(1f, 0.3f, 0.5f, 1f)));

        world.Signals.Connect(paddle.Id, Physics2DTriggerSystem.TriggerEnter, ball.Id, Physics2DTriggerSystem.TriggerEnter);

        float t = 0f;
        int triggersSeen = 0;
        // Strict 0 B steady-state managed allocation gate across 600 frames covering
        // EntityWorld(Space2D) + Transform2DStorage + Physics2DSyncSystem + Physics2DTriggerSystem + SignalBus
        // + Camera2D + Sprite2DRenderSystem + SpriteBatch + BackBufferClearPass + SpriteBatchPass + D3D12.
        AllocationGate.AssertZeroTotalAllocations(() =>
        {
            t += 1f / 60f;
            paddle.Position2D = new Vector2(-2f, MathF.Sin(t));
            host.Tick(1.0 / 60.0);
            var delivered = world.Signals.Delivered;
            for (int i = 0; i < delivered.Length; i++)
            {
                if (delivered[i].Id == Physics2DTriggerSystem.TriggerEnter)
                {
                    triggersSeen++;
                }
            }
        }, warmupFrames: 60, measuredFrames: 600);

        Assert.Equal(2, spriteBatch.SpritesDrawnLastFrame);
        Assert.True(triggersSeen > 0);
    }

    [Fact]
    public void Camera2D_TexturedSprite_RendersRightSideUp_D3D12Readback()
    {
        const uint width = 128;
        const uint height = 128;

        using var host = new AibouHostBuilder()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = width;
                o.InitialHeight = height;
            })
            .AddRenderGraph(o =>
            {
                o.Width = width;
                o.Height = height;
                o.ClearColor = Color4.Black;
                o.AddSprites();
            })
            .AddWorld2D()
            .AddWorldRendering()
            .Build();

        host.Start();

        var world = host.Services.GetRequiredService<EntityWorld>();
        var rhi = host.Services.GetRequiredService<IRHIDevice>();

        // 2x2 RGBA8 texture: top row (y=0) = pure RED, bottom row (y=1) = pure BLUE
        byte[] texBytes =
        [
            255, 0, 0, 255,  255, 0, 0, 255,
            0, 0, 255, 255,  0, 0, 255, 255
        ];
        RHITextureHandle texHandle = rhi.CreateTexture(new RHITextureDesc(
            2, 2, RHIFormat.R8G8B8A8_UNorm, RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst, DebugName: "TopRedBottomBlue"));
        rhi.UploadTexture2D(texHandle, texBytes, 2, 2);

        Entity cam = world.Spawn("Cam", Transform2D.Identity);
        cam.Set(Camera2D.CreatePrimary(pixelsPerUnit: 16f));

        // 4x4 world units centered at (0,0) => 64x64 pixels centered at (64,64), covering y=[32..96)
        Entity sprite = world.Spawn("Sprite", Transform2D.Identity);
        sprite.Set(SpriteRenderer2D.Create(new SpriteTexture(texHandle, 2, 2), new Vector2(4f, 4f)));

        host.Tick(1.0 / 60.0);

        byte[] rgba = new byte[width * height * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint rw, out uint rh));
        Assert.Equal(width, rw);
        Assert.Equal(height, rh);

        // Top half of sprite on screen (x=64, y=42): must be RED
        int topIdx = (int)((42 * width + 64) * 4);
        Assert.True(rgba[topIdx + 0] > 200 && rgba[topIdx + 2] < 50,
            $"Expected top half of sprite to be RED, got RGBA=({rgba[topIdx]},{rgba[topIdx + 1]},{rgba[topIdx + 2]},{rgba[topIdx + 3]})");

        // Bottom half of sprite on screen (x=64, y=86): must be BLUE
        int botIdx = (int)((86 * width + 64) * 4);
        Assert.True(rgba[botIdx + 2] > 200 && rgba[botIdx + 0] < 50,
            $"Expected bottom half of sprite to be BLUE, got RGBA=({rgba[botIdx]},{rgba[botIdx + 1]},{rgba[botIdx + 2]},{rgba[botIdx + 3]})");

        rhi.DestroyTexture(texHandle);
    }

    [Fact]
    public async Task ContentManager_LoadTextureAsync_And_GetOrUploadTexture()
    {
        // Minimal valid 1x1 red RGBA PNG
        byte[] png1x1Red = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

        var provider = new MemoryContentProvider();
        provider.Add("textures/red.png", png1x1Red);

        using var host = new AibouHostBuilder()
            .UseD3D12RHI(o =>
            {
                o.InitialWidth = 64;
                o.InitialHeight = 64;
            })
            .AddContentSystem()
            .AddRenderGraph(o =>
            {
                o.Width = 64;
                o.Height = 64;
                o.ClearColor = Color4.Black;
                o.AddSprites();
            })
            .Build();

        host.Start();

        var content = host.Services.GetRequiredService<ContentManager>();
        content.RegisterProvider(provider);
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        AssetHandle<AibouTexture> handle = await content.LoadTextureAsync("textures/red.png");
        Assert.True(handle.IsValid);
        Assert.True(content.TryGetTexture(handle, out AibouTexture? tex));
        Assert.NotNull(tex);
        Assert.Equal(1u, tex!.Width);
        Assert.Equal(1u, tex.Height);

        SpriteTexture gpu1 = renderer.GetOrUploadTexture(handle);
        SpriteTexture gpu2 = renderer.GetOrUploadTexture(handle);
        Assert.True(gpu1.IsValid);
        Assert.Equal(gpu1.Handle, gpu2.Handle);
        Assert.Equal(1u, gpu1.Width);
        Assert.Equal(1u, gpu1.Height);
    }
}
