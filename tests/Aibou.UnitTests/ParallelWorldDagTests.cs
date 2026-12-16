using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ParallelWorldDagTests
{
    private struct Health { public float Value { get; set; } }
    private struct Mana { public float Value { get; set; } }
    private struct Stamina { public float Value { get; set; } }

    private sealed class DisjointWriteSystem<TComp>(Action onExec) : IWorldSystem where TComp : unmanaged
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Write<TComp>();
        public void Execute(EntityWorld world, float deltaTime) => onExec();
    }

    private sealed class ReadHealthSystem(Action onExec) : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<Health>();
        public void Execute(EntityWorld world, float deltaTime) => onExec();
    }

    [Fact]
    public void SystemWavePlanner_PacksDisjointSystemsIntoSingleWaveAndSplitsConflicts()
    {
        var s1 = new DisjointWriteSystem<Health>(() => { });
        var s2 = new DisjointWriteSystem<Mana>(() => { });
        var s3 = new DisjointWriteSystem<Stamina>(() => { });
        var s4 = new ReadHealthSystem(() => { }); // Conflicts with s1 (Write<Health>)

        var waves = SystemWavePlanner.BuildWaves([s1, s2, s3, s4]);

        Assert.Equal(2, waves.Length);
        Assert.Equal(3, waves[0].Length); // s1, s2, s3 run in parallel in Wave 0
        Assert.Single(waves[1]);          // s4 runs after Wave 0 in Wave 1
    }

    [Fact]
    public void World_ExecutesParallelSystemWavesOnJobSchedulerWithZeroSteadyStateAllocations()
    {
        int c1 = 0, c2 = 0, c3 = 0, c4 = 0;
        var profiler = new FrameProfiler(64);

        using var host = AibouHostBuilder.Create()
            .AddJobScheduler(workerCount: 4)
            .AddWorld(maxEntities: 256)
            .UseFrameMiddleware(_ => new FrameProfilerMiddleware(profiler))
            .Build();

        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        world.AddSystem(new DisjointWriteSystem<Health>(() => Interlocked.Increment(ref c1)));
        world.AddSystem(new DisjointWriteSystem<Mana>(() => Interlocked.Increment(ref c2)));
        world.AddSystem(new DisjointWriteSystem<Stamina>(() => Interlocked.Increment(ref c3)));
        world.AddSystem(new ReadHealthSystem(() => Interlocked.Increment(ref c4)));

        // Warmup waves + workers
        host.RunFrames(10, 1.0 / 60.0);
        profiler.Reset();
        host.RunFrames(30, 1.0 / 60.0);

        var summary = profiler.ComputeSummary(warmupFramesToSkip: 0);
        Assert.Equal(0, summary.TotalManagedAllocatedBytes);
        Assert.Equal(40, c1);
        Assert.Equal(40, c2);
        Assert.Equal(40, c3);
        Assert.Equal(40, c4);
    }
}
