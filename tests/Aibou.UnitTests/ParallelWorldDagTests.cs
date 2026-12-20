using Aibou.Core.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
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

    private sealed class SerialSystem(Action onExec) : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        public void Execute(EntityWorld world, float deltaTime) => onExec();
    }

    [Fact]
    public void DependentSystemCanFinishWhileUnrelatedWriterIsStillRunning()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 3).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        using var readerFinished = new ManualResetEventSlim();
        using var manaStarted = new ManualResetEventSlim();
        int health = 0;
        int observed = 0;
        bool overlapped = false;
        var timeout = TimeSpan.FromSeconds(5);

        world.AddSystem(new DisjointWriteSystem<Health>(() =>
        {
            if (manaStarted.Wait(timeout))
            {
                health = 42;
            }
        }));
        world.AddSystem(new DisjointWriteSystem<Mana>(() =>
        {
            manaStarted.Set();
            overlapped = readerFinished.Wait(timeout);
        }));
        world.AddSystem(new ReadHealthSystem(() =>
        {
            observed = health;
            readerFinished.Set();
        }));

        world.BeginFrame(0);
        Assert.Equal(42, observed);
        Assert.True(overlapped, "Health reader waited for an unrelated mana writer.");
    }

    [Fact]
    public void ParallelSystemCannotRegisterAnotherSystemDuringATick()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 2).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        int calls = 0;
        var pending = new DisjointWriteSystem<Stamina>(() => calls++);
        bool register = true;
        world.AddSystem(new DisjointWriteSystem<Health>(() =>
        {
            if (register)
            {
                world.AddSystem(pending);
            }
        }));
        world.AddSystem(new DisjointWriteSystem<Mana>(() => { }));

        Assert.Throws<InvalidOperationException>(() => world.BeginFrame(0));
        register = false;
        pending.Access.Read<Health>();
        world.BeginFrame(0);
        Assert.Equal(0, calls);
        world.AddSystem(pending);
        world.BeginFrame(0);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void WorldInsideSchedulerCallbackDoesNotQueueAnUnjoinableGraph()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 1).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var scheduler = host.Services.GetRequiredService<JobScheduler>();
        int calls = 0;
        world.AddSystem(new DisjointWriteSystem<Health>(() => calls++));
        world.AddSystem(new ReadHealthSystem(() => calls++));
        var builder = new JobGraphBuilder();
        builder.Add(() => world.BeginFrame(0));
        scheduler.Complete(scheduler.Execute(builder.Compile()));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void WriterJoinsAllReadersSincePreviousWrite()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 3).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        using var readers = new CountdownEvent(2);
        int value = 0;
        int observations = 0;
        int joined = 0;
        var timeout = TimeSpan.FromSeconds(5);
        void Read()
        {
            readers.Signal();
            if (readers.Wait(timeout))
            {
                Interlocked.Add(ref observations, value);
            }
        }

        world.AddSystem(new DisjointWriteSystem<Health>(() => value = 7));
        world.AddSystem(new ReadHealthSystem(Read));
        world.AddSystem(new ReadHealthSystem(Read));
        world.AddSystem(new DisjointWriteSystem<Health>(() =>
        {
            joined = observations;
            value = 9;
        }));
        world.BeginFrame(0);
        Assert.Equal(14, joined);
        Assert.Equal(9, value);
    }

#if DEBUG
    [Fact]
    public void GraphWorkersEnforceRegisteredAccessAndRecoverAfterViolations()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 1).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var entity = world.Spawn();
        var health = world.Table<Health>();
        bool violate = true;
        world.AddSystem(new ReadHealthSystem(() =>
        {
            if (violate)
            {
                health.Set(entity.Id, default);
            }
        }));
        world.AddSystem(new DisjointWriteSystem<Health>(() => health.Set(entity.Id, default)));

        var error = Assert.Throws<InvalidOperationException>(() => world.BeginFrame(0));
        Assert.Contains("undeclared write", error.Message);
        Assert.Equal(0, health.Count);
        violate = false;
        world.BeginFrame(0);
        Assert.Equal(1, health.Count);
    }
#endif

    [Fact]
    public void FailedProducerSkipsDependentAndAllowsTheNextFrameToRun()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 2).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        var fault = new InvalidOperationException("producer failed");
        int attempts = 0;
        int reads = 0;
        world.AddSystem(new DisjointWriteSystem<Health>(() =>
        {
            if (++attempts == 1)
            {
                throw fault;
            }
        }));
        world.AddSystem(new DisjointWriteSystem<Mana>(() => { }));
        world.AddSystem(new ReadHealthSystem(() => reads++));

        Assert.Same(fault, Assert.Throws<InvalidOperationException>(() => world.BeginFrame(0)));
        Assert.Equal(0, reads);
        world.BeginFrame(0);
        Assert.Equal(1, reads);
    }

    [Fact]
    public void UndeclaredSystemFencesBothSidesOnCallerAfterPlanRebuild()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 2).AddWorld(maxEntities: 16).Build();
        host.Start();
        var world = host.Services.GetRequiredService<EntityWorld>();
        int caller = Environment.CurrentManagedThreadId;
        int writes = 0;
        int serialThread = 0;
        int observed = 0;
        int after = 0;
        world.AddSystem(new DisjointWriteSystem<Health>(() => Interlocked.Increment(ref writes)));
        world.AddSystem(new DisjointWriteSystem<Mana>(() => Interlocked.Increment(ref writes)));
        world.BeginFrame(0);
        world.AddSystem(new SerialSystem(() =>
        {
            serialThread = Environment.CurrentManagedThreadId;
            observed = writes;
        }));
        world.AddSystem(new DisjointWriteSystem<Stamina>(() => after = observed));
        world.BeginFrame(0);
        Assert.Equal(caller, serialThread);
        Assert.Equal(4, after);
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
