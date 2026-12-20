using System.Collections.Concurrent;
using Aibou.Core.Jobs;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class JobSchedulerTests
{
    [Fact]
    public void JobScheduler_ExecutesAllItemsExactlyOnceWithZeroProcessWideAllocations()
    {
        using var scheduler = new JobScheduler();
        const int count = 65536;
        var results = new int[count];

        JobRangeDelegate work = (start, end, _) =>
        {
            for (int i = start; i < end; i++)
            {
                results[i] = i + 1;
            }
        };

        // Warmup all worker threads
        for (int w = 0; w < 5; w++)
        {
            scheduler.DispatchParallelFor(count, 4096, work, adaptiveInlineThreshold: 1024);
        }

        // Verify 0 bytes allocated across calling thread + every persistent worker thread
        long totalWorkerAlloc = 0;
        for (int iter = 0; iter < 10; iter++)
        {
            scheduler.DispatchParallelFor(count, 4096, work, adaptiveInlineThreshold: 1024);
            totalWorkerAlloc += scheduler.LastDispatchAllocatedBytes;
        }

        Assert.Equal(0, totalWorkerAlloc);
        for (int i = 0; i < count; i++)
        {
            Assert.Equal(i + 1, results[i]);
        }
    }

    [Fact]
    public void JobScheduler_ReportsCallingThreadAndWorkerAllocationsSeparately()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        using var workerStarted = new ManualResetEventSlim();

        scheduler.DispatchParallelFor(64, 1, static (_, _, _) => { }, adaptiveInlineThreshold: 0);
        scheduler.DispatchParallelFor(64, 1, (start, _, workerIndex) =>
        {
            if (workerIndex == 0 && start == 0)
            {
                Assert.True(workerStarted.Wait(TimeSpan.FromSeconds(5)), "No worker joined the dispatch.");
            }
            else if (workerIndex > 0)
            {
                workerStarted.Set();
                GC.KeepAlive(new byte[128]);
            }
        }, adaptiveInlineThreshold: 0);

        Assert.True(scheduler.LastDispatchWorkerAllocatedBytes > 0);
        Assert.Equal(
            scheduler.LastDispatchMainThreadAllocatedBytes + scheduler.LastDispatchWorkerAllocatedBytes,
            scheduler.LastDispatchAllocatedBytes);

        scheduler.DispatchParallelFor(1, 1, static (_, _, _) => GC.KeepAlive(new byte[64]), adaptiveInlineThreshold: 2);
        Assert.Equal(0, scheduler.LastDispatchWorkerAllocatedBytes);
        Assert.True(scheduler.LastDispatchMainThreadAllocatedBytes >= 64);
        Assert.Equal(scheduler.LastDispatchMainThreadAllocatedBytes, scheduler.LastDispatchAllocatedBytes);
    }

    [Fact]
    public void JobScheduler_RepeatedDisposeReleasesTrackedNativeArenaAndWorkerResources()
    {
        const int iterations = 4;
        const int capacityBytes = 4096;

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var tracker = new Aibou.Core.Memory.MemoryBudgetTracker();
            using (var arena = new Aibou.Core.Memory.LinearArena(capacityBytes, tracker: tracker))
            using (var scheduler = new JobScheduler(workerCount: 2))
            {
                scheduler.DispatchParallelFor(1024, 64, static (_, _, _) => { }, adaptiveInlineThreshold: 0);
                arena.Allocate<byte>(256);
                Assert.Equal(capacityBytes, tracker.GetStats(Aibou.Core.Memory.MemoryDomain.UnmanagedArena).CurrentBytes);
            }

            Assert.Equal(0, tracker.GetStats(Aibou.Core.Memory.MemoryDomain.UnmanagedArena).CurrentBytes);
        }
    }

    [Fact]
    public void SystemAccessDescriptor_DetectsWriteConflictsAndAllowsDisjointReads()
    {
        var sysA = new SystemAccessDescriptor().Read<int>().Write<float>();
        var sysB = new SystemAccessDescriptor().Read<int>().Write<double>();
        var sysC = new SystemAccessDescriptor().Read<float>();

        Assert.False(sysA.ConflictsWith(sysB)); // Shared read<int> + disjoint writes -> parallel safe
        Assert.True(sysA.ConflictsWith(sysC));  // Write<float> conflicts with Read<float>
    }

    [Fact]
    public void JobScheduler_NestedDispatchFromWorkers_CompletesWithoutDeadlockOrCorruption()
    {
        using var scheduler = new JobScheduler(workerCount: 4);
        const int outerCount = 64;
        const int innerCount = 32;
        int[] outerSums = new int[outerCount];

        scheduler.DispatchParallelFor(outerCount, batchSize: 4, (start, end, _) =>
        {
            for (int i = start; i < end; i++)
            {
                int acc = 0;
                scheduler.DispatchParallelFor(innerCount, batchSize: 4, (inStart, inEnd, _) =>
                {
                    for (int j = inStart; j < inEnd; j++)
                    {
                        acc += j + 1;
                    }
                }, adaptiveInlineThreshold: 0);
                outerSums[i] = acc;
            }
        }, adaptiveInlineThreshold: 0);

        int expected = innerCount * (innerCount + 1) / 2;
        for (int i = 0; i < outerCount; i++)
        {
            Assert.Equal(expected, outerSums[i]);
        }
    }

    [Fact]
    public void JobScheduler_ConcurrentExternalCallers_SerializeCleanlyWithoutCorruption()
    {
        using var scheduler = new JobScheduler(workerCount: 4);
        const int items = 256;
        int[] resultsA = new int[items];
        int[] resultsB = new int[items];

        var t1 = new Thread(() =>
        {
            for (int round = 0; round < 10; round++)
            {
                scheduler.DispatchParallelFor(items, batchSize: 8, (s, e, _) =>
                {
                    for (int i = s; i < e; i++)
                    {
                        resultsA[i]++;
                    }
                }, adaptiveInlineThreshold: 0);
            }
        });

        var t2 = new Thread(() =>
        {
            for (int round = 0; round < 10; round++)
            {
                scheduler.DispatchParallelFor(items, batchSize: 8, (s, e, _) =>
                {
                    for (int i = s; i < e; i++)
                    {
                        resultsB[i]++;
                    }
                }, adaptiveInlineThreshold: 0);
            }
        });

        t1.Start();
        t2.Start();
        Assert.True(t1.Join(5000));
        Assert.True(t2.Join(5000));

        for (int i = 0; i < items; i++)
        {
            Assert.Equal(10, resultsA[i]);
            Assert.Equal(10, resultsB[i]);
        }
    }

    [Fact]
    public void JobScheduler_WorkerException_PropagatesAndSchedulerRemainsHealthy()
    {
        using var scheduler = new JobScheduler(workerCount: 4);

        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            scheduler.DispatchParallelFor(1024, batchSize: 16, (s, e, _) =>
            {
                if (s == 512)
                {
                    throw new InvalidOperationException("Simulated worker fault");
                }
            }, adaptiveInlineThreshold: 0);
        });
        Assert.Equal("Simulated worker fault", ex.Message);

        int[] counts = new int[256];
        scheduler.DispatchParallelFor(counts.Length, batchSize: 8, (s, e, _) =>
        {
            for (int i = s; i < e; i++)
            {
                counts[i] = i + 1;
            }
        }, adaptiveInlineThreshold: 0);

        for (int i = 0; i < counts.Length; i++)
        {
            Assert.Equal(i + 1, counts[i]);
        }
    }

    [Fact]
    public async Task JobScheduler_DisposeAsyncWaitsForWorkersAndIsIdempotent()
    {
        var scheduler = new JobScheduler(workerCount: 2);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task dispatch = Task.Run(() => scheduler.DispatchParallelFor(
            128,
            batchSize: 1,
            (_, _, _) =>
            {
                entered.Set();
                release.Wait();
            },
            adaptiveInlineThreshold: 0));

        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        ValueTask dispose = scheduler.DisposeAsync();
        Assert.False(dispose.IsCompleted);

        release.Set();
        await dispose.AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        await dispatch.WaitAsync(TimeSpan.FromSeconds(5));
        await scheduler.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => scheduler.DispatchParallelFor(1, 1, static (_, _, _) => { }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task JobScheduler_ConcurrentDisposeDrainsActiveDispatchBeforeStoppingWorkers(int threshold)
    {
        var scheduler = new JobScheduler(workerCount: 8);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task dispatch = Task.Factory.StartNew(
            () => scheduler.DispatchParallelFor(
                1,
                batchSize: 1,
                (_, _, _) =>
                {
                    entered.Set();
                    Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
                },
                adaptiveInlineThreshold: threshold),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        Task dispose = scheduler.DisposeAsync().AsTask();
        await Task.Delay(50);
        bool disposedEarly = dispose.IsCompleted;
        release.Set();

        await Task.WhenAll(dispatch, dispose).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(disposedEarly);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task JobScheduler_DisposeFromCallbackDoesNotDeadlockDispatch(int threshold)
    {
        var scheduler = new JobScheduler(workerCount: 8);

        Task dispatch = Task.Factory.StartNew(
            () => scheduler.DispatchParallelFor(
                1,
                batchSize: 1,
                (_, _, _) => scheduler.Dispose(),
                adaptiveInlineThreshold: threshold),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        await dispatch.WaitAsync(TimeSpan.FromSeconds(5));
        await scheduler.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task JobScheduler_SynchronousDisposeDoesNotRequireContextPumping()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        var context = new NonPumpingSynchronizationContext();
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                scheduler.Dispose();
                disposed.TrySetResult();
            }
            catch (Exception ex)
            {
                disposed.TrySetException(ex);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        })
        {
            IsBackground = true
        };
        thread.Start();

        try
        {
            await disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            context.PumpPending();
            await disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            throw;
        }
    }

    [Fact]
    public async Task JobScheduler_CompiledGraphRunsFanInOutWithoutWaveBarriers()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        using var independentStarted = new ManualResetEventSlim();
        using var releaseIndependent = new ManualResetEventSlim();
        using var joined = new ManualResetEventSlim();
        int branches = 0;

        var builder = new JobGraphBuilder();
        JobNodeHandle root = builder.Add(static () => { });
        JobNodeHandle left = builder.Add(() => Interlocked.Increment(ref branches), root);
        JobNodeHandle right = builder.Add(() => Interlocked.Increment(ref branches), root);
        builder.Add(() => joined.Set(), left, right);
        builder.Add(() =>
        {
            independentStarted.Set();
            releaseIndependent.Wait();
        });
        JobGraph graph = builder.Compile();

        try
        {
            JobHandle fence = scheduler.Execute(graph);
            Assert.True(independentStarted.Wait(TimeSpan.FromSeconds(5)));
            Assert.True(joined.Wait(TimeSpan.FromSeconds(5)),
                "The dependent chain waited for an unrelated ready node.");
            Assert.Equal(2, branches);
            Assert.False(scheduler.IsCompleted(fence));
            releaseIndependent.Set();
            scheduler.Complete(fence);
        }
        finally
        {
            releaseIndependent.Set();
        }
    }

    [Fact]
    public void JobScheduler_CompiledGraphIsReusableAndRejectsStaleFences()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        int runs = 0;
        var builder = new JobGraphBuilder();
        builder.Add(() => Interlocked.Increment(ref runs));
        JobGraph graph = builder.Compile();

        JobHandle first = scheduler.Execute(graph);
        scheduler.Complete(first);
        Assert.Equal(1, runs);

        JobHandle second = scheduler.Execute(graph);
        Assert.Throws<InvalidOperationException>(() => scheduler.Complete(first));
        scheduler.Complete(second);
        Assert.Equal(2, runs);
    }

    [Fact]
    public void JobScheduler_CompiledGraphFaultPropagatesAndSkipsDependents()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        using var independentStarted = new ManualResetEventSlim();
        int independentRuns = 0;
        int dependentRuns = 0;
        var builder = new JobGraphBuilder();
        JobNodeHandle fault = builder.Add(() =>
        {
            Assert.True(independentStarted.Wait(TimeSpan.FromSeconds(5)));
            throw new InvalidOperationException("graph fault");
        });
        builder.Add(() => Interlocked.Increment(ref dependentRuns), fault);
        builder.Add(() =>
        {
            Interlocked.Increment(ref independentRuns);
            independentStarted.Set();
        });

        JobHandle fence = scheduler.Execute(builder.Compile());

        var ex = Assert.Throws<InvalidOperationException>(() => scheduler.Complete(fence));
        Assert.Equal("graph fault", ex.Message);
        Assert.Equal(0, dependentRuns);
        Assert.Equal(1, independentRuns);
    }

    [Fact]
    public async Task JobScheduler_CancelStopsPendingGraphNodesAndDisposeDrainsRunningNodes()
    {
        var scheduler = new JobScheduler(workerCount: 2);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int dependentRuns = 0;
        var builder = new JobGraphBuilder();
        JobNodeHandle root = builder.Add(() =>
        {
            entered.Set();
            release.Wait();
        });
        builder.Add(() => Interlocked.Increment(ref dependentRuns), root);
        JobHandle fence = scheduler.Execute(builder.Compile());

        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        scheduler.Cancel(fence);
        Task dispose = scheduler.DisposeAsync().AsTask();
        Assert.False(dispose.IsCompleted);
        release.Set();

        await dispose.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Throws<OperationCanceledException>(() => scheduler.Complete(fence));
        Assert.Equal(0, dependentRuns);
        Assert.Throws<ObjectDisposedException>(() => scheduler.Execute(new JobGraphBuilder().Compile()));
    }

    [Fact]
    public void JobScheduler_CompiledGraphHasZeroSteadyStateCallbackAllocations()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        var builder = new JobGraphBuilder();
        builder.Add(static () => { });
        builder.Add(static () => { });
        JobGraph graph = builder.Compile();

        for (int i = 0; i < 5; i++)
        {
            scheduler.Complete(scheduler.Execute(graph));
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
        {
            scheduler.Complete(scheduler.Execute(graph));
        }

        long callerBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, callerBytes);
        Assert.Equal(0, scheduler.LastGraphAllocatedBytes);
    }

    private sealed class NonPumpingSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _callbacks = new();

        public override void Post(SendOrPostCallback callback, object? state) =>
            _callbacks.Enqueue((callback, state));

        public void PumpPending()
        {
            while (_callbacks.TryDequeue(out var callback))
            {
                callback.Callback(callback.State);
            }
        }
    }
}
