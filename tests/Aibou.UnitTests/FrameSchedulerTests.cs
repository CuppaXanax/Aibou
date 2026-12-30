using Aibou.Animation.Curves;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.Core.Time;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class FrameSchedulerTests
{
    private sealed class NoPost : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) =>
            throw new InvalidOperationException("Frame wait used SynchronizationContext.");
    }

    [Fact]
    public void StructuralMutationCannotOverlapAnOwnerButLaneCanMigrate()
    {
        using var world = new EntityWorld(4);
        var entity = world.Spawn();
        var table = world.Table<int>();
        Exception? spawn = null, set = null, despawn = null, pump = null;
        world.EnqueueCommand(w =>
        {
            var thread = new Thread(() =>
            {
                spawn = Record.Exception(() => w.Spawn());
                set = Record.Exception(() => table.Set(entity.Id, 1));
                despawn = Record.Exception(() => w.Despawn(entity.Id));
                pump = Record.Exception(w.Frames.BeginFrame);
            });
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        });
        world.CommitCommands();
        Assert.IsType<InvalidOperationException>(spawn);
        Assert.IsType<InvalidOperationException>(set);
        Assert.IsType<InvalidOperationException>(despawn);
        Assert.IsType<InvalidOperationException>(pump);
        var next = new Thread(() => set = Record.Exception(() => table.Set(entity.Id, 2)));
        next.Start();
        Assert.True(next.Join(TimeSpan.FromSeconds(5)));
        Assert.Null(set);
        Assert.Equal(2, table.GetReadOnlyRef(entity.Id));
    }

    [Fact]
    public void FixedJoinDeliversJobFaultOnlyAtRequestedStep()
    {
        using var jobs = new JobScheduler(0);
        using var frames = new FrameScheduler();
        var builder = new JobGraphBuilder();
        builder.Add(() => throw new FormatException());
        var wait = frames.JoinAtFixedStepAsync(jobs.Execute(builder.Compile()), 2).AsTask();
        frames.StepFixed();
        Assert.False(wait.IsCompleted);
        frames.StepFixed();
        Assert.IsType<FormatException>(wait.Exception?.InnerException);
    }

    [Fact]
    public void SnapshotAndFixedStepsIgnoreContextAndPause()
    {
        using var world = new EntityWorld(4) { IsPaused = true, FixedTimestep = .25f };
        var frames = world.Frames;
        List<int> order = [];
        async Task Script()
        {
            await frames.NextAsync();
            order.Add(1);
            await frames.NextAsync();
            order.Add(2);
            var delayed = frames.DelayGameAsync(TimeSpan.FromSeconds(.5));
            await frames.NextFixedUpdateAsync();
            order.Add(3);
            await delayed;
            order.Add(4);
            await frames.EndOfFrameAsync();
            order.Add(5);
        }
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(new NoPost());
            Task task = Script();
            world.BeginFrame(0);
            Assert.Equal([1], order);
            world.EndFrame(0);
            world.BeginFrame(0);
            Assert.Equal([1, 2], order);
            world.StepFixed(.25f);
            Assert.Equal([1, 2, 3], order);
            world.StepFixed(.25f);
            world.EndFrame(0);
            Assert.True(task.IsCompletedSuccessfully);
            Assert.Equal([1, 2, 3, 4, 5], order);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public async Task ConsumedSourceRejectsStaleTokensAndDoubleConsumption()
    {
#pragma warning disable CA2012 // Deliberately misuse the pooled source to test its stale and pending token checks.
        using var frames = new FrameScheduler();
        var first = frames.NextAsync();
        frames.BeginFrame();
        await first;
        var second = frames.NextAsync();
        Assert.Throws<InvalidOperationException>(() => first.GetAwaiter().GetResult());
        Assert.Throws<InvalidOperationException>(() => second.GetAwaiter().GetResult());
        frames.BeginFrame();
        await second;
        Assert.Throws<InvalidOperationException>(() => second.GetAwaiter().GetResult());
#pragma warning restore CA2012
    }

    [Fact]
    public void WarmAsyncLoopDoesNotAllocate()
    {
        using var frames = new FrameScheduler();
        int resumed = 0;
        async Task Loop()
        {
            for (int i = 0; i < 110; i++)
            {
                await frames.NextFixedUpdateAsync();
                resumed++;
            }
        }
        Task task = Loop();
        for (int i = 0; i < 10; i++)
        {
            frames.StepFixed();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            frames.StepFixed();
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(110, resumed);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void CancellationRacesOnlyResumeOnceOnOwnerPump()
    {
        using var frames = new FrameScheduler();
        int owner = Environment.CurrentManagedThreadId;
        for (int i = 0; i < 32; i++)
        {
            using var cts = new CancellationTokenSource();
            int calls = 0, thread = 0;
            async Task Script()
            {
                try
                {
                    await frames.NextAsync(cts.Token);
                }
                finally
                {
                    calls++;
                    thread = Environment.CurrentManagedThreadId;
                }
            }
            var script = Script();
            var cancel = new Thread(cts.Cancel);
            cancel.Start();
            frames.BeginFrame();
            cancel.Join();
            frames.BeginFrame();
            Assert.True(script.IsCanceled || script.IsCompletedSuccessfully);
            Assert.Equal(1, calls);
            Assert.Equal(owner, thread);
        }
    }

    [Fact]
    public void RetirementAndShutdownCancelWithoutAnotherTick()
    {
        using var world = new EntityWorld(2);
        var id = world.Spawn().Id;
        var lifetime = world.Registry.GetLifetime(id);
        var player = new TimelinePlayer(new AnimationTimeline());
        var cue = world.ScriptsFor(lifetime).Start(ct => player.WaitForCueAsync("hit", ct));
        world.Despawn(id);
        world.RetireCommands();
        Assert.True(cue.IsCanceled);
        for (int i = 0; i < 254; i++)
        {
            world.Despawn(world.Spawn().Id);
            world.RetireCommands();
        }
        Assert.Equal(id, world.Spawn().Id);
        Assert.False(world.Registry.IsAlive(lifetime));
        Assert.Throws<InvalidOperationException>(() => world.ScriptsFor(lifetime));
        var pending = world.Frames.DelayRealAsync(TimeSpan.FromDays(1)).AsTask();
        var script = world.Frames.Scripts.Start(ct => world.Frames.NextAsync(ct));
        world.Shutdown();
        Assert.True(pending.IsCanceled);
        Assert.True(script.IsCanceled);
    }

    [Fact]
    public void DueStepThenOwnerSerialThenRegistrationOrder()
    {
        using var world = new EntityWorld(2);
        var a = world.ScriptsFor(world.Registry.GetLifetime(world.Spawn().Id));
        var b = world.ScriptsFor(world.Registry.GetLifetime(world.Spawn().Id));
        var calls = new List<int>();
        async ValueTask Script(int n, ulong due)
        {
            await world.Frames.JoinAtFixedStepAsync(JobHandle.Completed, due);
            calls.Add(n);
        }
        _ = b.Start(_ => Script(3, 1));
        _ = b.Start(_ => Script(0, 0));
        _ = a.Start(_ => Script(1, 1));
        _ = a.Start(_ => Script(2, 1));
        world.StepFixed(1f / 60);
        Assert.Equal([0, 1, 2, 3], calls);
    }

    [Fact]
    public void SeekAndResetDoNotDeliverSkippedCues()
    {
        var timeline = new AnimationTimeline { Duration = 2 };
        timeline.AddCue(1, "hit");
        var player = new TimelinePlayer(timeline);
        var stale = player.WaitForCueAsync("hit").AsTask();
        player.Seek(1.5f);
        Assert.True(stale.IsCanceled);
        var next = player.WaitForCueAsync("hit").AsTask();
        player.Reset();
        Assert.True(next.IsCanceled);
        var active = player.WaitForCueAsync("hit").AsTask();
        player.Advance(1);
        Assert.True(active.IsCompletedSuccessfully);
    }

    [Fact]
    public void PausedWorldPumpsRealDeadlinesAndObservesScriptFaults()
    {
        using var world = new EntityWorld(2) { IsPaused = true };
        var real = world.Frames.DelayRealAsync(TimeSpan.Zero).AsTask();
        var game = world.Frames.DelayGameAsync(TimeSpan.Zero).AsTask();
        world.BeginFrame(0);
        Assert.True(real.IsCompletedSuccessfully);
        Assert.False(game.IsCompleted);
        _ = world.Frames.Scripts.Start(async ct =>
        {
            await world.Frames.NextFixedUpdateAsync(ct);
            throw new FormatException();
        });
        var fault = Assert.Throws<AggregateException>(() => world.StepFixed(world.FixedTimestep));
        Assert.True(game.IsCompletedSuccessfully);
        Assert.IsType<FormatException>(fault.InnerException);
    }

    private sealed class Producer<T>(JobScheduler jobs, EntityId target, int offset, List<int> log) : IWorldSystem
    {
        public TickPhase Phase => TickPhase.PrePhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Write<T>();
        public void Execute(EntityWorld world, float deltaTime) =>
            jobs.DispatchParallelFor(16, 1, (start, _, _) =>
            {
                int n = start + offset;
                world.Signals.Emit(new(target, target, default, n));
                world.EnqueueCommand(_ => log.Add(n));
                world.Despawn(default);
            }, adaptiveInlineThreshold: 0);
    }

    [Fact]
    public void GraphEffectsAreMergedByNodeAndChunk()
    {
        foreach (int workers in new[] { 0, 1, 4, Environment.ProcessorCount })
        {
            using var host = AibouHostBuilder.Create().AddJobScheduler(workers).AddWorld(4).Build();
            host.Start();
            var jobs = host.Services.GetRequiredService<JobScheduler>();
            var world = host.Services.GetRequiredService<EntityWorld>();
            var id = world.Spawn().Id;
            List<int> log = [];
            world.AddSystem(new Producer<int>(jobs, id, 0, log));
            world.AddSystem(new Producer<float>(jobs, id, 16, log));
            for (int i = 0; i < 4; i++)
            {
                world.BeginFrame(0);
                if (i != 0)
                {
                    Assert.Equal(Enumerable.Range(0, 32), log);
                    Assert.Equal(log, world.Signals.Delivered.ToArray().Select(s => (int)s.Value));
                    log.Clear();
                }
                world.EndFrame(0);
            }
        }
    }
}
