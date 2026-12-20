using System.Numerics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WorldTests
{
    [Fact]
    public void Hierarchy_DeepChainsIncludeRootAndRejectCyclesWithoutMutation()
    {
        using var world = new EntityWorld(257, WorldSpace.Space2D | WorldSpace.Space3D);
        var root = world.Spawn();
        root.Position = Vector3.UnitX;
        root.Position2D = Vector2.UnitX;
        var leaf = root;
        for (int i = 1; i < 257; i++)
        {
            var child = world.Spawn();
            child.SetParent(leaf);
            child.Position = Vector3.UnitX;
            child.Position2D = Vector2.UnitX;
            leaf = child;
        }

        world.Transforms.Propagate();
        world.Transforms2D.Propagate();
        Assert.Equal(257f, leaf.WorldMatrix.Translation.X);
        Assert.Equal(257f, world.Transforms2D.WorldMatrices[leaf.Id.SlotIndex].Translation.X);
        Assert.Throws<InvalidOperationException>(() => root.SetParent(leaf));
        Assert.Throws<InvalidOperationException>(() => leaf.SetParent(leaf));
        Assert.Equal(257f, leaf.WorldMatrix2D.Translation.X);
        Assert.Equal(257f, leaf.WorldMatrix.Translation.X);
    }

    [Fact]
    public void Hierarchy_ReparentAndFreeDetachOnlyDirectChildrenInBothStores()
    {
        using var world = new EntityWorld(6, WorldSpace.Space2D | WorldSpace.Space3D);
        var root = world.Spawn();
        var first = world.Spawn();
        var moved = world.Spawn();
        var last = world.Spawn();
        var grandchild = world.Spawn();
        var other = world.Spawn();
        root.Position = Vector3.UnitY;
        first.SetParent(root);
        moved.SetParent(root);
        last.SetParent(root);
        grandchild.SetParent(first);
        moved.SetParent(other);
        world.Transforms.Propagate();
        root.Destroy();
        world.RetireCommands();
        var recycled = world.Spawn();
        recycled.Position = Vector3.UnitX;
        Assert.Equal(Vector3.Zero, first.WorldMatrix.Translation);
        foreach (var child in new[] { first, last, recycled })
        {
            Assert.True(world.Transforms.IsRoot(child.Id));
            Assert.True(world.Transforms2D.IsRoot(child.Id));
        }
        Assert.False(world.Transforms.IsRoot(moved.Id));
        Assert.False(world.Transforms2D.IsRoot(grandchild.Id));
        world.Reset();
        var a = world.Spawn();
        var b = world.Spawn();
        world.Transforms2D.SetParent(a.Id, b.Id);
        Assert.Throws<InvalidOperationException>(() => b.SetParent(a));
        Assert.True(world.Transforms.IsRoot(b.Id));
        Assert.Throws<InvalidOperationException>(() => world.Transforms2D.SetParent(b.Id, a.Id));
    }

    [Fact]
    public void Entity_RejectsStaleWritesAndForeignParentsEvenWhenSlotsMatch()
    {
        using var world = new EntityWorld(2, WorldSpace.Space2D | WorldSpace.Space3D);
        using var other = new EntityWorld(1);
        var root = world.Spawn();
        var child = world.Spawn();
        var foreign = other.Spawn();
        Assert.Equal(root.Id, foreign.Id);
        Assert.Throws<InvalidOperationException>(() => child.SetParent(foreign));
        var table = world.Table<int>();
        root.Destroy();
        world.RetireCommands();
        var replacement = world.Spawn();
        Assert.Throws<InvalidOperationException>(() => table.Set(root.Id, 3));
        replacement.Set(42);
        child.SetParent(replacement);
        Assert.Throws<InvalidOperationException>(() => root.Set(7));
        Assert.Throws<InvalidOperationException>(() => root.Position = Vector3.One);
        Assert.Throws<InvalidOperationException>(() => root.Depth2D = 1f);
        Assert.Throws<InvalidOperationException>(() => child.SetParent(root));
        Assert.False(world.Transforms.IsRoot(child.Id));
        Assert.Equal(Vector3.Zero, replacement.Position);
        Assert.Equal(0f, replacement.Depth2D);
        Assert.Equal(42, replacement.GetRef<int>());
    }

    [Fact]
    public void ComponentTable_DistantSlotsUseSparseMemoryAndPreserveGenerationOnSwap()
    {
        const int capacity = 1 << 24;
        var first = new EntityId(0, 1);
        var last = new EntityId(capacity - 1, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var table = new ComponentTable<int>(capacity, 16);
        table.Set(first, 1);
        table.Set(last, 2);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(bytes < 2_000_000, $"Two entries allocated {bytes} bytes.");
        Assert.False(table.Has(new EntityId(capacity / 2, 1)));
        Assert.True(table.Remove(first));
        Assert.Throws<InvalidOperationException>(() => table.Set(new EntityId(last.SlotIndex, 1), 3));
        Assert.Equal(2, table.GetRef(last));
        Assert.Equal(last, table.Entities[0]);
    }

    private struct VelocityData
    {
        public Vector3 Linear;
    }

    private sealed class VelocityIntegrationSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.FixedPhysics;

        public void Execute(EntityWorld world, float dt)
        {
            var table = world.Table<VelocityData>();
            var velocities = table.Values;
            var entities = table.Entities;
            var transforms = world.Transforms;

            var positions = transforms.Positions;
            for (int i = 0; i < velocities.Length; i++)
            {
                positions[entities[i].SlotIndex] += velocities[i].Linear * dt;
            }
        }
    }

    private sealed class HeroActor : Actor
    {
        public int TickCount { get; private set; }
        public bool Destroyed { get; private set; }
        public override void OnTick(float deltaTime) => TickCount++;
        public override void OnDestroy() => Destroyed = true;
    }

    [Fact]
    public void ComponentTable_SwapAndPopPreservesRemainingEntities()
    {
        using var host = AibouHostBuilder.Create().AddWorld(maxEntities: 64).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var e1 = world.Spawn("E1");
        var e2 = world.Spawn("E2");
        var e3 = world.Spawn("E3");
        e1.Set(new VelocityData { Linear = Vector3.UnitX });
        e2.Set(new VelocityData { Linear = Vector3.UnitY });
        e3.Set(new VelocityData { Linear = Vector3.UnitZ });

        Assert.True(e1.Remove<VelocityData>());
        Assert.False(e1.Has<VelocityData>());
        Assert.Equal(Vector3.UnitY, e2.GetRef<VelocityData>().Linear);
        Assert.Equal(Vector3.UnitZ, e3.GetRef<VelocityData>().Linear);
        Assert.Equal(2, world.Table<VelocityData>().Count);
    }

    [Fact]
    public void World_HierarchyDetachmentPauseAndDeferredDespawn()
    {
        using var host = AibouHostBuilder.Create().AddWorld(maxEntities: 64).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();

        var root = world.SpawnActor<HeroActor>("Root");
        root.Position = new Vector3(3, 0, 0);

        var child = world.Spawn("Child");
        child.SetParent(root.Entity);
        child.Position = new Vector3(0, 2, 0);

        host.Tick(1.0 / 60.0);
        Assert.Equal(new Vector3(3, 2, 0), child.WorldMatrix.Translation);

        // Destroying root detaches child cleanly on deferred despawn
        root.Destroy();
        host.Tick(1.0 / 60.0);
        Assert.True(root.Destroyed);
        Assert.False(root.IsAlive);
        Assert.Equal(1, world.EntityCount);

        host.Tick(1.0 / 60.0);
        Assert.Equal(new Vector3(0, 2, 0), child.WorldMatrix.Translation);
    }

    [Fact]
    public async Task WorldShutdownCancelsWaitersAndResetsOnlyOnce()
    {
        using var world = new EntityWorld(maxEntities: 16);
        int resets = 0;
        world.OnReset += () => resets++;
        var waiting = world.WaitForCommandAsync();
        world.Shutdown();
        world.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(1, resets);
        Assert.Throws<ObjectDisposedException>(() => world.EnqueueCommand(_ => { }));
    }

    [Fact]
    public void WorldPreventsNestedCommitsAndRecoversAfterAnException()
    {
        using var world = new EntityWorld(maxEntities: 16);
        world.EnqueueCommand(w => w.CommitCommands());
        world.EnqueueCommand(w => w.Spawn("next"));
        Assert.Throws<InvalidOperationException>(() => world.CommitCommands());
        Assert.Equal(1, world.CommitCommands());
        Assert.Equal(1, world.EntityCount);
    }

    [Fact]
    public void World_CommandQueueCommitsAtBoundaryAndRetiresDeferredDespawn()
    {
        using var world = new EntityWorld(maxEntities: 16);
        EntityId spawned = EntityId.Invalid;
        world.EnqueueCommand(w => spawned = w.Spawn("queued").Id);

        Assert.Equal(0, world.EntityCount);
        Assert.Equal(1, world.CommitCommands());
        Assert.True(world.IsAlive(spawned));

        world.Despawn(spawned);
        Assert.True(world.IsAlive(spawned));
        world.RetireCommands();
        Assert.False(world.IsAlive(spawned));
    }

    [Fact]
    public void World_100kEntities_ZeroGcSimulationAndActorInterop()
    {
        const int count = 100_000;
        var profiler = new FrameProfiler(128);
        using var host = AibouHostBuilder.Create()
            .AddWorld(maxEntities: 131072)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.AddSystem(new VelocityIntegrationSystem());

        var velTable = world.Table<VelocityData>();
        Entity first = default;
        for (int i = 0; i < count; i++)
        {
            var e = world.Spawn();
            if (i == 0)
            {
                first = e;
            }

            velTable.Set(e.Id, new VelocityData { Linear = new Vector3(1.0f, 0.5f, -0.25f) });
        }

        var hero = world.SpawnActor<HeroActor>("Hero");
        hero.Position = new Vector3(10, 0, 0);
        Assert.Equal(count + 1, world.EntityCount);

        host.RunFrames(5, 1.0 / 60.0);
        profiler.Reset();
        host.RunFrames(60, 1.0 / 60.0);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);
        Assert.True(first.Position.X > 1.0f);
        Assert.Equal(65, hero.TickCount);
        Assert.True(summary.AvgFrameMs < 25.0, $"Expected fast 100k entity tick, got {summary.AvgFrameMs:F2} ms");
    }
}
