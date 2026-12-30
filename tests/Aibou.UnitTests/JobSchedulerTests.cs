using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Aibou.Core.Diagnostics;
using Aibou.Core.Jobs;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class JobSchedulerTests
{
    [Fact]
    public void JoinSkipsUnrelatedReadyGraphsWhenEveryWorkerIsBusy()
    {
        using var jobs = new JobScheduler(1);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var blocker = new JobGraphBuilder();
        blocker.Add(() =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(5));
        });
        var busy = jobs.Execute(blocker.Compile());
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            int caller = Environment.CurrentManagedThreadId;
            int unrelated = 0;
            var other = new JobGraphBuilder();
            other.Add(() => unrelated++);
            var handle = jobs.Execute(other.Compile());
            var target = new JobGraphBuilder();
            target.Add(() => Assert.Equal(caller, Environment.CurrentManagedThreadId));
            jobs.Complete(jobs.Execute(target.Compile()));
            Assert.Equal(0, unrelated);
            jobs.Cancel(handle);
        }
        finally
        {
            release.Set();
        }
        jobs.Complete(busy);
    }

    [Fact]
    public void CooperativeFrameJoinDoesNotDrainBackgroundQueue()
    {
        using var jobs = new JobScheduler(0);
        int count = 0;
        var background = new JobGraphBuilder();
        background.Add(() => count++);
        var handle = jobs.Execute(background.Compile(), JobPriority.Background);
        var frame = new JobGraphBuilder();
        frame.Add(() => Assert.Equal(0, count));
        jobs.Complete(jobs.Execute(frame.Compile()));
        Assert.Equal(0, jobs.PumpBackground(TimeSpan.Zero));
        Assert.Equal(1, jobs.PumpBackground(TimeSpan.FromSeconds(1)));
        jobs.Complete(handle);
        Assert.Equal(1, count);
    }

    [Fact]
    public void JoiningCallerRunsTargetNodeAndRangeUsesFreeWorkers()
    {
        using var jobs = new JobScheduler(3);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var parallel = new Barrier(2);
        var blocker = new JobGraphBuilder();
        blocker.Add(() =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        });
        var bg = jobs.Execute(blocker.Compile(), JobPriority.Background);
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            var target = new JobGraphBuilder();
            target.Add(() => jobs.DispatchParallelFor(2, 1, (_, _, _) =>
                Assert.True(parallel.SignalAndWait(TimeSpan.FromSeconds(5))), adaptiveInlineThreshold: 0));
            jobs.Complete(jobs.Execute(target.Compile()));
        }
        finally
        {
            release.Set();
        }
        jobs.Complete(bg);
    }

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
    public void JobScheduler_IndependentGraphRunsWhileAnotherWorkerIsBlocked()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        using var blockerEntered = new ManualResetEventSlim();
        using var releaseBlocker = new ManualResetEventSlim();
        using var independentStarted = new ManualResetEventSlim();

        var blockerBuilder = new JobGraphBuilder();
        blockerBuilder.Add(() =>
        {
            blockerEntered.Set();
            releaseBlocker.Wait();
        });
        var independentBuilder = new JobGraphBuilder();
        independentBuilder.Add(() => independentStarted.Set());

        JobHandle blocker = scheduler.Execute(blockerBuilder.Compile());
        JobHandle independent = default;
        try
        {
            Assert.True(blockerEntered.Wait(TimeSpan.FromSeconds(5)));
            independent = scheduler.Execute(independentBuilder.Compile());
            Assert.True(independentStarted.Wait(TimeSpan.FromSeconds(5)),
                "A free worker was not woken for an independent graph.");
            Assert.False(scheduler.IsCompleted(blocker));
        }
        finally
        {
            releaseBlocker.Set();
        }

        scheduler.Complete(blocker);
        scheduler.Complete(independent);
    }

    [Fact]
    public async Task JobScheduler_RangeDispatchDoesNotWaitForGraphWorker()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        using var blockerEntered = new ManualResetEventSlim();
        using var releaseBlocker = new ManualResetEventSlim();
        var builder = new JobGraphBuilder();
        builder.Add(() =>
        {
            blockerEntered.Set();
            releaseBlocker.Wait();
        });
        JobHandle blocker = scheduler.Execute(builder.Compile());
        int processed = 0;

        try
        {
            Assert.True(blockerEntered.Wait(TimeSpan.FromSeconds(5)));
            Task dispatch = Task.Run(() => scheduler.DispatchParallelFor(
                64,
                batchSize: 1,
                (_, _, _) => Interlocked.Increment(ref processed),
                adaptiveInlineThreshold: 0));
            Assert.True(await Task.WhenAny(dispatch, Task.Delay(TimeSpan.FromSeconds(5))) == dispatch,
                "Range dispatch waited for a worker blocked in an unrelated graph callback.");
            await dispatch;
            Assert.Equal(64, processed);
        }
        finally
        {
            releaseBlocker.Set();
        }

        scheduler.Complete(blocker);
    }

    [Fact]
    public void JobScheduler_RepeatedFanOutBeyondWorkerCountKeepsWorkersDraining()
    {
        const int workerCount = 3;
        const int rounds = 6;
        const int fanOut = workerCount * 2;
        using var scheduler = new JobScheduler(workerCount);
        using var barrier = new Barrier(workerCount);
        int[] executions = new int[rounds * fanOut];
        int[] workerIds = new int[executions.Length];

        var builder = new JobGraphBuilder();
        JobNodeHandle previous = builder.Add(static () => { });
        for (int round = 0; round < rounds; round++)
        {
            var leaves = new JobNodeHandle[fanOut];
            for (int leaf = 0; leaf < fanOut; leaf++)
            {
                int index = round * fanOut + leaf;
                leaves[leaf] = builder.Add(() =>
                {
                    Interlocked.Increment(ref executions[index]);
                    Volatile.Write(ref workerIds[index], Environment.CurrentManagedThreadId);
                    Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(5)),
                        "A repeated fan-out did not run on all persistent workers.");
                }, previous);
            }

            previous = builder.Add(static () => { }, leaves);
        }

        JobGraph graph = builder.Compile();
        scheduler.Complete(scheduler.Execute(graph));

        Assert.All(executions, count => Assert.Equal(1, count));
        Assert.True(workerIds.Distinct().Count() >= workerCount);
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
    public void JobScheduler_ReportsCallbackExecutionOnCurrentThread()
    {
        using var scheduler = new JobScheduler(workerCount: 2);
        Assert.False(scheduler.IsExecutingOnCurrentThread);

        bool graphCallbackObserved = false;
        var builder = new JobGraphBuilder();
        builder.Add(() => Volatile.Write(ref graphCallbackObserved, scheduler.IsExecutingOnCurrentThread));
        scheduler.Complete(scheduler.Execute(builder.Compile()));
        Assert.True(graphCallbackObserved);
        Assert.False(scheduler.IsExecutingOnCurrentThread);

        bool dispatchCallbackObserved = false;
        scheduler.DispatchParallelFor(64, 1, (_, _, _) =>
            Volatile.Write(ref dispatchCallbackObserved, scheduler.IsExecutingOnCurrentThread),
            adaptiveInlineThreshold: 0);
        Assert.True(dispatchCallbackObserved);
        Assert.False(scheduler.IsExecutingOnCurrentThread);
    }

    [Fact]
    public async Task JobScheduler_ConcurrentGraphSubmissionsReceiveUniqueGenerations()
    {
        using var scheduler = new JobScheduler(workerCount: 4);
        const int graphCount = 32;
        var graphs = new JobGraph[graphCount];
        var submissions = new Task<JobHandle>[graphCount];
        using var start = new ManualResetEventSlim();
        for (int i = 0; i < graphCount; i++)
        {
            var builder = new JobGraphBuilder();
            builder.Add(static () => { });
            graphs[i] = builder.Compile();
        }

        for (int i = 0; i < graphCount; i++)
        {
            int graphIndex = i;
            submissions[i] = Task.Run(() =>
            {
                start.Wait();
                return scheduler.Execute(graphs[graphIndex]);
            });
        }

        start.Set();
        JobHandle[] handles = await Task.WhenAll(submissions).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(graphCount, handles.Select(handle => handle.Generation).Distinct().Count());
        foreach (JobHandle handle in handles)
        {
            scheduler.Complete(handle);
        }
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
    public void JobScheduler_FaultMetricDoesNotReportCancellation()
    {
        long faults = 0;
        long cancellations = 0;
        using var faultMetricObserved = new ManualResetEventSlim();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == EngineDiagnostics.MeterName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.jobs.graph.fault.count")
            {
                if (Interlocked.Add(ref faults, measurement) > 0)
                {
                    faultMetricObserved.Set();
                }
            }
            else if (instrument.Name == "aibou.jobs.graph.cancel.count")
            {
                Interlocked.Add(ref cancellations, measurement);
            }
        });
        listener.Start();

        using var scheduler = new JobScheduler(workerCount: 2);
        var builder = new JobGraphBuilder();
        builder.Add(static () => throw new InvalidOperationException("instrumented fault"));

        Assert.Throws<InvalidOperationException>(() => scheduler.Complete(scheduler.Execute(builder.Compile())));
        Assert.True(faultMetricObserved.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, Volatile.Read(ref faults));
        Assert.Equal(0, Volatile.Read(ref cancellations));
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
    public async Task JobScheduler_ConcurrentExecuteCancelAndDisposeDrainsAcceptedSubmission()
    {
        for (int iteration = 0; iteration < 8; iteration++)
        {
            using var scheduler = new JobScheduler(workerCount: 1);
            using var start = new ManualResetEventSlim();
            using var entered = new ManualResetEventSlim();
            using var release = new ManualResetEventSlim();
            var builder = new JobGraphBuilder();
            builder.Add(() =>
            {
                entered.Set();
                release.Wait();
            });
            JobGraph graph = builder.Compile();

            Task<JobHandle?> submission = Task.Run<JobHandle?>(() =>
            {
                start.Wait();
                try
                {
                    return scheduler.Execute(graph);
                }
                catch (ObjectDisposedException)
                {
                    return null;
                }
            });
            Task dispose = Task.Run(async () =>
            {
                start.Wait();
                await scheduler.DisposeAsync();
            });

            JobHandle? accepted = null;
            try
            {
                start.Set();
                accepted = await submission.WaitAsync(TimeSpan.FromSeconds(5));
                if (accepted is JobHandle fence)
                {
                    Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
                    scheduler.Cancel(fence);
                }
            }
            finally
            {
                start.Set();
                release.Set();
            }

            await dispose.WaitAsync(TimeSpan.FromSeconds(5));
            if (accepted is JobHandle acceptedFence)
            {
                Assert.Throws<OperationCanceledException>(() => scheduler.Complete(acceptedFence));
            }
        }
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
