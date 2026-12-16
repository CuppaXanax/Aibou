using System.Numerics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WorldTests
{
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
