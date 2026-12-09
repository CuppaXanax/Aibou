using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Content.Serialization;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Memory;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Runtime;
using Aibou.World;
using Aibou.World.Components;
using Xunit;

namespace Aibou.Tests;

public sealed class EngineTests
{
    [Fact]
    public void LinearArena_AllocatesAndResetsWithZeroLeak()
    {
        var tracker = new MemoryBudgetTracker();
        using (var arena = new LinearArena(64 * 1024, 64, tracker))
        {
            var span = arena.Allocate<Matrix4x4>(16, zeroInit: true);
            Assert.Equal(16, span.Length);
            Assert.True(arena.UsedBytes >= 16 * 64);

            arena.Reset();
            Assert.Equal((nuint)0, arena.UsedBytes);
            Assert.True(arena.HighWaterMarkBytes >= 16 * 64);
        }
        Assert.Equal(0, tracker.GetStats(MemoryDomain.UnmanagedArena).CurrentBytes);
    }

    [Fact]
    public void UnmanagedPool_RejectsStaleGenerationalHandles()
    {
        using var pool = new UnmanagedPool<Vector4>(8);
        var h1 = pool.Allocate(new Vector4(1, 2, 3, 4));
        Assert.True(pool.IsValid(h1));
        Assert.Equal(new Vector4(1, 2, 3, 4), pool.GetRef(h1));

        Assert.True(pool.Free(h1));
        Assert.False(pool.IsValid(h1));

        var h2 = pool.Allocate(new Vector4(5, 6, 7, 8));
        Assert.Equal(h1.Index, h2.Index);
        Assert.NotEqual(h1.Generation, h2.Generation);
        Assert.False(pool.IsValid(h1));
        Assert.True(pool.IsValid(h2));
    }

    [Fact]
    public void FixedRingQueue_EnforcesCapacityAndFifoOrder()
    {
        var q = new FixedRingQueue<int>(4);
        Assert.True(q.TryEnqueue(10));
        Assert.True(q.TryEnqueue(20));
        Assert.True(q.TryEnqueue(30));
        Assert.True(q.TryEnqueue(40));
        Assert.False(q.TryEnqueue(50));

        Assert.True(q.TryDequeue(out int a) && a == 10);
        Assert.True(q.TryDequeue(out int b) && b == 20);
        Assert.True(q.TryEnqueue(50));
        Assert.Equal(3, q.Count);
    }

    [Fact]
    public async Task GltfAndVrmImporters_ProduceDecoupledRuntimeAssetsWithLodsAndMeshlets()
    {
        var importer = new GltfVrmAssetImporter();

        using var pbrStream = new MemoryStream(SampleAssetGenerator.GeneratePbrGltf2Glb());
        var pbrPkg = await importer.ImportModelAsync("test.glb", pbrStream);
        Assert.Single(pbrPkg.Meshes);
        Assert.Equal(3, pbrPkg.Meshes[0].Lods.Length);
        Assert.NotEmpty(pbrPkg.Meshes[0].Lods[0].Meshlets);
        Assert.Equal(MaterialShadingModel.PbrMetallicRoughness, pbrPkg.Materials[0].ShadingModel);

        // Verify .aiboubin binary cooking round-trip
        using var cooked = new MemoryStream();
        AibouBinaryCodec.WriteMesh(cooked, pbrPkg.Meshes[0]);
        cooked.Position = 0;
        AibouMesh decoded = AibouBinaryCodec.ReadMesh(cooked);
        Assert.Equal(pbrPkg.Meshes[0].Vertices.Length, decoded.Vertices.Length);
        Assert.Equal(pbrPkg.Meshes[0].Lods.Length, decoded.Lods.Length);

        using var vrmStream = new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar());
        var vrmPkg = await importer.ImportModelAsync("avatar.vrm", vrmStream);
        Assert.Equal(MaterialShadingModel.MToon, vrmPkg.Materials[0].ShadingModel);
        Assert.NotNull(vrmPkg.Skeleton);
        Assert.Equal(4, vrmPkg.Skeleton!.Joints.Length);
        Assert.True(vrmPkg.ExpressionMorphMap.ContainsKey("happy"));
        Assert.Single(vrmPkg.Animations);
    }

    [Fact]
    public async Task EndToEnd_D3D12RenderGraph_ZeroSteadyStateManagedAllocations()
    {
        var profiler = new FrameProfiler(256);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = 320; o.InitialHeight = 180; })
            .AddContentSystem()
            .AddContentProvider(_ => new InMemoryTestProvider())
            .AddAnimationSystem()
            .AddRenderer(o => { o.Width = 320; o.Height = 180; })
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        var anim = host.Services.GetRequiredService<IAnimationSystem>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        var vrmHandle = await content.LoadModelAsync("mem://avatar.vrm");
        Assert.True(content.TryGetModel(vrmHandle, out var vrm) && vrm is not null);
        var defHandle = anim.CreateInstance(vrm!.Skeleton, morphTargetCount: 3);
        anim.PlayClip(defHandle, vrm.Animations[0], loop: true);
        renderer.Scene.AddInstance(vrm.Meshes[0], vrm.Materials[0], Matrix4x4.Identity, defHandle);

        // Warmup frames (uploads GPU buffers, settles JIT)
        host.RunFrames(20);
        profiler.Reset();

        // Steady-state measurement: 60 frames must allocate 0 managed bytes!
        host.RunFrames(60);
        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);
        Assert.Equal(0, summary.TotalGen0Collections);
    }

    [Fact]
    public async Task HybridWorld_PropagatesHierarchyAndSyncsWithZeroSteadyStateAllocations()
    {
        var profiler = new FrameProfiler(128);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = 320; o.InitialHeight = 180; })
            .AddContentSystem()
            .AddContentProvider(_ => new InMemoryTestProvider())
            .AddAnimationSystem()
            .AddRenderer(o => { o.Width = 320; o.Height = 180; })
            .AddWorld()
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var content = host.Services.GetRequiredService<IContentManager>();
        var world = host.Services.GetRequiredService<Aibou.World.World>();

        var modelHandle = await content.LoadModelAsync("mem://avatar.vrm");
        var root = world.SpawnActor("Root");
        root.Position = new Vector3(2f, 0f, 0f);

        var child = world.SpawnActor("AvatarChild");
        child.SetParent(root);
        child.Position = new Vector3(0f, 1.5f, 0f);
        world.BindModelAnimation(child.Entity, modelHandle);
        child.Set(RenderModelData.Create(modelHandle));

        host.RunFrames(15);
        Assert.Equal(new Vector3(2f, 1.5f, 0f), child.WorldMatrix.Translation);

        profiler.Reset();
        host.RunFrames(60);
        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);
        Assert.Equal(0, summary.TotalGen0Collections);

        child.Destroy();
        host.Tick(1.0 / 60.0);
        Assert.Equal(1, world.EntityCount);
    }

    private struct VelocityData
    {
        public Vector3 Linear;
    }

    private sealed class VelocityIntegrationSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.FixedPhysics;

        public void Execute(Aibou.World.World world, float dt)
        {
            var table = world.Table<VelocityData>();
            var velocities = table.Values;
            var entities = table.Entities;
            var transforms = world.Transforms;

            for (int i = 0; i < velocities.Length; i++)
            {
                ref var node = ref transforms.GetNodeBySlotRef(entities[i].SlotIndex);
                node.Local.Position += velocities[i].Linear * dt;
                node.Dirty = true;
            }
        }
    }

    private sealed class HeroActor : Actor
    {
        public int TickCount { get; private set; }
        public override void OnTick(float deltaTime) => TickCount++;
    }

    [Fact]
    public void World_100kEntities_ZeroGcSimulationAndActorInterop()
    {
        const int count = 100_000;
        var profiler = new FrameProfiler(128);
        using IAibouHost host = AibouHostBuilder.Create()
            .AddWorld(maxEntities: 131072)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<Aibou.World.World>();
        world.AddSystem(new VelocityIntegrationSystem());

        // Gear 1: Spawn 100,000 pure-DOD entities with unmanaged VelocityData (0 per-entity heap objects)
        var velTable = world.Table<VelocityData>();
        Entity first = default;
        for (int i = 0; i < count; i++)
        {
            var e = world.Spawn();
            if (i == 0) first = e;
            velTable.Set(e.Id, new VelocityData { Linear = new Vector3(1.0f, 0.5f, -0.25f) });
        }

        // Gear 2: Spawn an AActor-style hero in the exact same World
        var hero = world.SpawnActor<HeroActor>("Hero");
        hero.Position = new Vector3(10, 0, 0);

        Assert.Equal(count + 1, world.EntityCount);

        // Warmup 5 frames, then measure 60 frames (= 6,000,000 entity updates!)
        host.RunFrames(5, 1.0 / 60.0);
        profiler.Reset();
        host.RunFrames(60, 1.0 / 60.0);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);
        Assert.Equal(0, summary.TotalGen0Collections);
        Assert.True(first.Position.X > 1.0f);
        Assert.Equal(65, hero.TickCount);
        Assert.True(summary.AvgFrameMs < 25.0, $"Expected fast 100k entity tick, got {summary.AvgFrameMs:F2} ms");
    }

    [Fact]
    public void D3D12Rhi_DeferredDeletionResizeAndShaderReload_WorkCleanly()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = 320; o.InitialHeight = 180; })
            .AddContentSystem()
            .AddRenderer(o => { o.Width = 320; o.Height = 180; })
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        host.RunFrames(3);

        // Verify fence-retired deferred release enqueues and later flushes cleanly
        var tempBuf = rhi.CreateBuffer(new RhiBufferDesc(1024, RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst));
        rhi.DestroyBuffer(tempBuf);
        Assert.True(rhi.PendingDeferredReleases >= 1);

        host.RunFrames(4);
        Assert.Equal(0, rhi.PendingDeferredReleases);

        // Verify live resize + shader reload work cleanly without crashing
        renderer.Resize(480, 270);
        renderer.ReloadShaders();
        host.RunFrames(4);
        Assert.Equal(0, rhi.PendingDeferredReleases);

        byte[] readback = new byte[480 * 270 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), readback, out uint rw, out uint rh));
        Assert.Equal(480u, rw);
        Assert.Equal(270u, rh);
    }

    private sealed class SolidColor2DPass(Color4 clearColor) : IRenderPass
    {
        private RenderGraphResourceId _backBuffer;
        public string Name => "SolidColor2DPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public void Setup(RenderGraphBuilder builder)
        {
            _backBuffer = builder.FindTexture("BackBuffer");
            builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext context)
        {
            context.CommandList.ClearRenderTarget(context.GetTexture(_backBuffer), clearColor);
        }
    }

    [Fact]
    public void RenderGraphOnly_Custom2DPass_Zero3DOverheadAndZeroSteadyStateAllocations()
    {
        var profiler = new FrameProfiler(128);
        using IAibouHost host = AibouHostBuilder.Create()
            .UseD3D12Rhi(o => { o.InitialWidth = 128; o.InitialHeight = 128; })
            .AddRenderGraph(o => { o.Width = 128; o.Height = 128; })
            .AddRenderPass(_ => new SolidColor2DPass(new Color4(0.0f, 1.0f, 0.5f, 1.0f)))
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var rhi = host.Services.GetRequiredService<IRhiDevice>();
        var renderer = host.Services.GetRequiredService<RendererSubsystem>();

        Assert.Equal(1, renderer.RenderGraphPassesCount); // Only the 2D pass — zero 3D passes!

        host.RunFrames(35);
        profiler.Reset();
        host.RunFrames(30);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);

        byte[] rgba = new byte[128 * 128 * 4];
        Assert.True(rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), rgba, out uint w, out uint h));
        Assert.Equal(128u, w);
        Assert.Equal(128u, h);
        // Verify pixel (0,0) matches our 2D pass clear color (R~0, G~255, B~128)
        Assert.True(rgba[0] <= 2 && rgba[1] >= 253 && rgba[2] >= 125 && rgba[2] <= 130);
    }

    private sealed class TestScene(string name, bool blocksBelow) : IGameScene
    {
        public string Name => name;
        public bool BlocksUpdateBelow => blocksBelow;
        public int Updates { get; private set; }
        public int FixedUpdates { get; private set; }
        public bool Entered { get; private set; }
        public bool Exited { get; private set; }

        public void OnEnter(IAibouServiceProvider services) => Entered = true;
        public void OnUpdate(float deltaTime) => Updates++;
        public void OnFixedUpdate(float fixedDeltaTime) => FixedUpdates++;
        public void OnExit() => Exited = true;
    }

    [Fact]
    public void RuntimeSceneStack_OverlayAndLifecycle_WorkCleanly()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .AddRuntime()
            .Build();

        host.Start();
        var scenes = host.Services.GetRequiredService<SceneStack>();
        var clock = host.Services.GetRequiredService<GameClock>();
        var lifecycle = host.Services.GetRequiredService<IAppLifecycle>();

        var gameplay = new TestScene("Gameplay", blocksBelow: true);
        var pauseOverlay = new TestScene("PauseOverlay", blocksBelow: true);

        scenes.Push(gameplay);
        host.RunFrames(3, 1.0 / 60.0);
        Assert.True(gameplay.Entered);
        Assert.Equal(3, gameplay.Updates);
        Assert.True(gameplay.FixedUpdates >= 2);

        // Push blocking pause overlay -> gameplay stops ticking while overlay ticks
        scenes.Push(pauseOverlay);
        host.RunFrames(2, 1.0 / 60.0);
        Assert.Equal(3, gameplay.Updates);
        Assert.Equal(2, pauseOverlay.Updates);

        // Suspend lifecycle -> nothing ticks
        lifecycle.TransitionTo(AppLifecycleState.Suspended);
        host.RunFrames(2, 1.0 / 60.0);
        Assert.Equal(2, pauseOverlay.Updates);

        // Resume and pop pause overlay -> gameplay resumes cleanly
        lifecycle.TransitionTo(AppLifecycleState.Running);
        scenes.Pop();
        host.Tick(1.0 / 60.0);
        Assert.True(pauseOverlay.Exited);
        Assert.Equal(4, gameplay.Updates);
        Assert.InRange(clock.FixedInterpolationAlpha, 0f, 1f);
    }

    private sealed class InMemoryTestProvider : IContentProvider
    {
        public string Name => "InMemoryTest";
        public bool CanHandle(string uri) => uri.StartsWith("mem://", StringComparison.OrdinalIgnoreCase);
        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(SampleAssetGenerator.GenerateVrm1HumanoidAvatar(), writable: false));
    }
}
