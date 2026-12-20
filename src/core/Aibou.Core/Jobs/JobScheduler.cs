using System.Runtime.ExceptionServices;
using System.Threading;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Jobs;

/// <summary>
/// Provides a persistent, statically provisioned worker-thread pool for parallel range execution with adaptive inline fallback and zero steady-state managed allocations across all threads.
/// </summary>
public sealed class JobScheduler : IDisposable, IAsyncDisposable
{
    private const int BrowserWorkerCountLimit = 2;

#pragma warning disable AIBOU012 // Nested dispatch needs the current worker identity, isolated per thread and restored on exit.
    [ThreadStatic]
    private static JobScheduler? s_executingScheduler;

    [ThreadStatic]
    private static int s_executingWorkerIndex;
#pragma warning restore AIBOU012

    private readonly Lock _dispatchLock = new();
    private readonly Thread[] _workers;
    private readonly AutoResetEvent[] _wakeEvents;
    private readonly int[] _workerExecutionStates;
    private readonly long[] _workerDispatchGenerations;
    private readonly AutoResetEvent _allDoneEvent = new(false);
    private readonly long[] _workerAllocDeltas;
    private readonly TaskCompletionSource[] _workerStopped;
    private readonly Task[] _workerStoppedTasks;
    private readonly object _disposeLock = new();
    private readonly object _graphsLock = new();
    private readonly object _graphQueueLock = new();
    private readonly Queue<GraphWorkItem> _graphQueue = new(256);
    private readonly ManualResetEventSlim _graphsDrained = new(true);
    private volatile bool _disposing;
    private volatile bool _stopWorkers;
    private Task? _disposeTask;

    private JobRangeDelegate? _activeBody;
    private Exception? _firstException;
    private int _totalItems;
    private int _batchSize;
    private int _nextIndex;
    private int _activeWorkers;
    private long _dispatchGeneration;
    private int _activeGraphs;
    private long _nextGraphGeneration;
    private int _nextWakeWorker = -1;

    /// <summary>Gets the worker count.</summary>
    public int WorkerCount => _workers.Length;
    /// <summary>Gets the total concurrency.</summary>
    public int TotalConcurrency => _workers.Length + 1;
    /// <summary>Gets or sets the last dispatch allocated bytes.</summary>
    public long LastDispatchAllocatedBytes { get; private set; }
    /// <summary>Gets the calling-thread managed bytes allocated by the last top-level dispatch.</summary>
    public long LastDispatchMainThreadAllocatedBytes { get; private set; }
    /// <summary>Gets the combined worker-thread managed bytes allocated by the last top-level dispatch.</summary>
    public long LastDispatchWorkerAllocatedBytes { get; private set; }
    /// <summary>Gets the worker-side managed bytes allocated while executing the most recently completed graph.</summary>
    public long LastGraphAllocatedBytes { get; private set; }
    /// <summary>Gets whether the current thread is executing this scheduler's callback.</summary>
    public bool IsExecutingOnCurrentThread => ReferenceEquals(s_executingScheduler, this);

    /// <summary>Initializes a new instance of <see cref="JobScheduler"/>.</summary>
    public JobScheduler(int? workerCount = null)
    {
        int browserDefaultCount = Environment.ProcessorCount > 1
            ? System.Math.Clamp(Environment.ProcessorCount - 1, 1, BrowserWorkerCountLimit)
            : 0;
        int defaultCount = OperatingSystem.IsBrowser()
            ? browserDefaultCount
            : System.Math.Max(1, Environment.ProcessorCount - 1);
        int count = workerCount ?? defaultCount;
        _workers = new Thread[count];
        _wakeEvents = new AutoResetEvent[count];
        _workerExecutionStates = new int[count];
        _workerDispatchGenerations = new long[count];
        _workerAllocDeltas = new long[checked(count + 1)];
        _workerStopped = new TaskCompletionSource[count];
        _workerStoppedTasks = new Task[count];

        for (int i = 0; i < count; i++)
        {
            _wakeEvents[i] = new AutoResetEvent(false);
            _workerStopped[i] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _workerStoppedTasks[i] = _workerStopped[i].Task;
            int workerSlot = i;
            var t = new Thread(() => WorkerLoop(workerSlot))
            {
                Name = $"Aibou.JobWorker.{workerSlot + 1}",
                IsBackground = true
            };
            _workers[i] = t;
            t.Start();
        }
    }

    /// <summary>
    /// Executes <paramref name="body"/> across [0, <paramref name="totalItems"/>).
    /// Runs inline on the calling thread when <paramref name="totalItems"/> is below <paramref name="adaptiveInlineThreshold"/> to avoid wake-up overhead.
    /// </summary>
    public JobHandle DispatchParallelFor(
        int totalItems,
        int batchSize,
        JobRangeDelegate body,
        int adaptiveInlineThreshold = 16384)
    {
        ArgumentNullException.ThrowIfNull(body);
        ObjectDisposedException.ThrowIf(_disposing, this);

        if (totalItems <= 0)
        {
            if (!ReferenceEquals(s_executingScheduler, this))
            {
                LastDispatchAllocatedBytes = 0;
                LastDispatchMainThreadAllocatedBytes = 0;
                LastDispatchWorkerAllocatedBytes = 0;
            }
            return JobHandle.Completed;
        }

        // Nested dispatch from inside an active worker or main-thread chunk executes inline
        // so it cannot corrupt or deadlock the enclosing parallel dispatch.
        if (ReferenceEquals(s_executingScheduler, this))
        {
            body(0, totalItems, s_executingWorkerIndex);
            return JobHandle.Completed;
        }

        ulong gen;
        double? waitMilliseconds;
        Exception? fault;
        lock (_dispatchLock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);

            if (_workers.Length == 0 || totalItems < adaptiveInlineThreshold)
            {
                var previousScheduler = s_executingScheduler;
                int previousIndex = s_executingWorkerIndex;
                s_executingScheduler = this;
                s_executingWorkerIndex = 0;
                long before = GC.GetAllocatedBytesForCurrentThread();
                try
                {
#pragma warning disable AIBOU035 // Inline dispatch must finish before another dispatch or disposal can reuse worker state.
                    body(0, totalItems, 0);
#pragma warning restore AIBOU035
                }
                finally
                {
                    s_executingScheduler = previousScheduler;
                    s_executingWorkerIndex = previousIndex;
                    LastDispatchMainThreadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    LastDispatchWorkerAllocatedBytes = 0;
                    LastDispatchAllocatedBytes = LastDispatchMainThreadAllocatedBytes;
                }
                return JobHandle.Completed;
            }

            _activeBody = body;
            _firstException = null;
            _totalItems = totalItems;
            _batchSize = System.Math.Max(1, batchSize);
            Volatile.Write(ref _nextIndex, 0);
            gen = unchecked((ulong)Interlocked.Increment(ref _dispatchGeneration));
            Array.Clear(_workerAllocDeltas, 1, _workerAllocDeltas.Length - 1);

            int dispatchWorkers = 0;
            for (int i = 0; i < _workers.Length; i++)
            {
                if (Interlocked.CompareExchange(ref _workerExecutionStates[i], 2, 0) == 0)
                {
                    Volatile.Write(ref _workerDispatchGenerations[i], unchecked((long)gen));
                    dispatchWorkers++;
                }
            }

            Volatile.Write(ref _activeWorkers, dispatchWorkers);
            for (int i = 0; i < _wakeEvents.Length; i++)
            {
                if (Volatile.Read(ref _workerDispatchGenerations[i]) == unchecked((long)gen))
                {
                    _wakeEvents[i].Set();
                }
            }
            if (dispatchWorkers == 0)
            {
                _allDoneEvent.Set();
            }

            long mainBefore = GC.GetAllocatedBytesForCurrentThread();
            var prevScheduler = s_executingScheduler;
            int prevWorkerIndex = s_executingWorkerIndex;
            s_executingScheduler = this;
            s_executingWorkerIndex = 0;
            try
            {
                DrainChunks(workerIndex: 0);
            }
#pragma warning disable CA1031 // Capture any user-job exception to rethrow after all workers complete.
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref _firstException, ex, null);
                Volatile.Write(ref _nextIndex, totalItems);
            }
#pragma warning restore CA1031
            finally
            {
                s_executingScheduler = prevScheduler;
                s_executingWorkerIndex = prevWorkerIndex;
                _workerAllocDeltas[0] = GC.GetAllocatedBytesForCurrentThread() - mainBefore;
            }

            // Wait via kernel event signaled by the last worker (no Thread.Sleep(1) 15.6ms penalty)
            bool recordWaitDuration = EngineDiagnostics.JobWaitDurationMs.Enabled;
            long waitStartTimestamp = recordWaitDuration ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            _allDoneEvent.WaitOne();
            waitMilliseconds = recordWaitDuration
                ? System.Diagnostics.Stopwatch.GetElapsedTime(waitStartTimestamp).TotalMilliseconds
                : null;

            LastDispatchMainThreadAllocatedBytes = Volatile.Read(ref _workerAllocDeltas[0]);
            long workerAlloc = 0;
            for (int i = 1; i < _workerAllocDeltas.Length; i++)
            {
                workerAlloc += Volatile.Read(ref _workerAllocDeltas[i]);
            }
            LastDispatchWorkerAllocatedBytes = workerAlloc;
            LastDispatchAllocatedBytes = LastDispatchMainThreadAllocatedBytes + workerAlloc;
            _activeBody = null;

            fault = _firstException;
            _firstException = null;
        }

        // Meter listeners run synchronously and may call back into the scheduler.
        EngineDiagnostics.RecordJobDispatch(waitMilliseconds);
        if (fault is not null)
        {
            ExceptionDispatchInfo.Throw(fault);
        }

        return new JobHandle(gen);
    }

#pragma warning disable AIBOU034 // A graph owns a stable monitor for the lifetime of its mutable execution state.
    /// <summary>Schedules a compiled dependency graph and returns its completion fence without blocking.</summary>
    public JobHandle Execute(JobGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        int readyCount = 0;
        bool completedImmediately = false;
        GraphCompletionSnapshot completionSnapshot = default;
        JobHandle handle;

        lock (graph.Sync)
        {
            if (graph.IsRunning)
            {
                throw new InvalidOperationException("A compiled job graph cannot execute concurrently with itself.");
            }

            lock (_graphsLock)
            {
                ObjectDisposedException.ThrowIf(_disposing, this);
                if (_activeGraphs++ == 0)
                {
                    _graphsDrained.Reset();
                }

                long generationValue = Interlocked.Increment(ref _nextGraphGeneration);
                if (generationValue == 0)
                {
                    generationValue = Interlocked.Increment(ref _nextGraphGeneration);
                }
                ulong generation = unchecked((ulong)generationValue);

                graph.Owner = this;
                graph.Generation = generation;
                graph.IsCancelled = false;
                graph.StopRequested = false;
                graph.Fault = null;
                graph.AllocatedBytes = 0;
                graph.IsRunning = true;
                graph.UnfinishedNodes = graph.NodeCount;
                graph.CompletedNodes = 0;
                Array.Copy(graph.InitialPrerequisiteCounts, graph.RemainingPrerequisites, graph.NodeCount);
                Array.Clear(graph.NodeStates);

                lock (_graphQueueLock)
                {
                    for (int node = 0; node < graph.NodeCount; node++)
                    {
                        if (graph.RemainingPrerequisites[node] == 0)
                        {
                            graph.NodeStates[node] = 1;
                            _graphQueue.Enqueue(new GraphWorkItem(graph, generation, node));
                            readyCount++;
                        }
                    }
                }

                if (graph.NodeCount == 0)
                {
                    graph.IsRunning = false;
                    completedImmediately = true;
                    completionSnapshot = new GraphCompletionSnapshot(0, Faulted: false, Cancelled: false);
                }
                else
                {
                    WakeWorkers(readyCount);
                }

                handle = new JobHandle(generation, graph, this);
            }
        }

        if (completedImmediately)
        {
            LastGraphAllocatedBytes = 0;
            RecordGraphCompletion(completionSnapshot);
            NotifyGraphFinished();
        }
        else
        {
            if (_workers.Length == 0)
            {
                while (TryDequeueGraphNode(out GraphWorkItem item))
                {
                    RunGraphNode(item, workerIndex: 0);
                }
            }
        }

        return handle;
    }

    /// <summary>Blocks until the fence completes and rethrows any graph fault or cancellation.</summary>
    public void Complete(JobHandle handle)
    {
        if (!handle.IsValid || handle.Graph is null)
        {
            return;
        }

        if (!ReferenceEquals(handle.Owner, this))
        {
            throw new ArgumentException("The job fence belongs to a different scheduler.", nameof(handle));
        }

        JobGraph graph = handle.Graph;
        bool recordWait = EngineDiagnostics.JobWaitDurationMs.Enabled;
        long start = recordWait ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? fault;
        bool cancelled;
        lock (graph.Sync)
        {
            ValidateFence(graph, handle);
            if (graph.IsRunning && ReferenceEquals(s_executingScheduler, this))
            {
                throw new InvalidOperationException("A scheduler callback cannot synchronously join a graph using the same worker pool.");
            }

            while (graph.IsRunning)
            {
                Monitor.Wait(graph.Sync);
                ValidateFence(graph, handle);
            }

            ValidateFence(graph, handle);
            fault = graph.Fault;
            cancelled = graph.IsCancelled;
        }

        double? elapsedMilliseconds = recordWait
            ? System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds
            : null;
        EngineDiagnostics.RecordJobDispatch(elapsedMilliseconds);
        fault?.Throw();
        if (cancelled)
        {
            throw new OperationCanceledException("The scheduled job graph was cancelled.");
        }
    }

    /// <summary>Gets whether a fence has completed, without waiting or propagating its result.</summary>
    public bool IsCompleted(JobHandle handle)
    {
        if (!handle.IsValid || handle.Graph is null)
        {
            return true;
        }

        if (!ReferenceEquals(handle.Owner, this))
        {
            throw new ArgumentException("The job fence belongs to a different scheduler.", nameof(handle));
        }

        lock (handle.Graph.Sync)
        {
            ValidateFence(handle.Graph, handle);
            return !handle.Graph.IsRunning;
        }
    }

    /// <summary>Cancels queued and not-yet-ready nodes; already-running callbacks are allowed to finish.</summary>
    public void Cancel(JobHandle handle)
    {
        if (!handle.IsValid || handle.Graph is null)
        {
            return;
        }

        if (!ReferenceEquals(handle.Owner, this))
        {
            throw new ArgumentException("The job fence belongs to a different scheduler.", nameof(handle));
        }

        JobGraph graph = handle.Graph;
        bool finished = false;
        GraphCompletionSnapshot completionSnapshot = default;
        lock (graph.Sync)
        {
            ValidateFence(graph, handle);
            if (!graph.IsRunning || graph.IsCancelled)
            {
                return;
            }

            graph.IsCancelled = true;
            graph.StopRequested = true;
            for (int node = 0; node < graph.NodeCount; node++)
            {
                if (graph.NodeStates[node] is 0 or 1)
                {
                    graph.NodeStates[node] = 3;
                    graph.UnfinishedNodes--;
                }
            }

            finished = FinishGraphIfDone(graph, out completionSnapshot);
        }

        if (finished)
        {
            RecordGraphCompletion(completionSnapshot);
            NotifyGraphFinished();
        }
    }

    private static void ValidateFence(JobGraph graph, JobHandle handle)
    {
        if (!ReferenceEquals(graph.Owner, handle.Owner) || graph.Generation != handle.Generation)
        {
            throw new InvalidOperationException("The job fence is stale; its graph has been reused.");
        }
    }

    private bool TryDequeueGraphNode(out GraphWorkItem item)
    {
        lock (_graphQueueLock)
        {
            return _graphQueue.TryDequeue(out item);
        }
    }

    private bool HasQueuedGraphNodes
    {
        get
        {
            lock (_graphQueueLock)
            {
                return _graphQueue.Count != 0;
            }
        }
    }

    private void WakeWorkers(int count)
    {
        int workerCount = _wakeEvents.Length;
        int wakeCount = System.Math.Min(count, workerCount);
        for (int wake = 0; wake < wakeCount; wake++)
        {
            bool assigned = false;
            for (int attempt = 0; attempt < workerCount; attempt++)
            {
                int worker = (int)((uint)Interlocked.Increment(ref _nextWakeWorker) % (uint)workerCount);
                if (Interlocked.CompareExchange(ref _workerExecutionStates[worker], 2, 0) == 0)
                {
                    _wakeEvents[worker].Set();
                    assigned = true;
                    break;
                }
            }

            if (!assigned)
            {
                break;
            }
        }
    }

    private void RunGraphNode(GraphWorkItem item, int workerIndex)
    {
        JobGraph graph = item.Graph;
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        lock (graph.Sync)
        {
            if (graph.Generation != item.Generation || graph.NodeStates[item.Node] != 1)
            {
                return;
            }

            graph.NodeStates[item.Node] = 2;
        }

        var previousScheduler = s_executingScheduler;
        int previousWorkerIndex = s_executingWorkerIndex;
        s_executingScheduler = this;
        s_executingWorkerIndex = workerIndex;
        Exception? fault = null;
        try
        {
            graph.Callbacks[item.Node]();
        }
#pragma warning disable CA1031 // Capture callback faults and surface them to the joining thread.
        catch (Exception ex)
        {
            fault = ex;
        }
#pragma warning restore CA1031
        finally
        {
            s_executingScheduler = previousScheduler;
            s_executingWorkerIndex = previousWorkerIndex;
        }

        int readyCount = 0;
        bool finished;
        GraphCompletionSnapshot completionSnapshot;
        lock (graph.Sync)
        {
            if (graph.Generation != item.Generation || graph.NodeStates[item.Node] != 2)
            {
                return;
            }

            graph.NodeStates[item.Node] = 3;
            graph.UnfinishedNodes--;
            graph.CompletedNodes++;
            if (fault is not null)
            {
                graph.Fault ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fault);
                graph.StopRequested = true;
            }

            if (graph.StopRequested)
            {
                for (int node = 0; node < graph.NodeCount; node++)
                {
                    if (graph.NodeStates[node] is 0 or 1)
                    {
                        graph.NodeStates[node] = 3;
                        graph.UnfinishedNodes--;
                    }
                }
            }
            else
            {
                int childStart = graph.SuccessorOffsets[item.Node];
                int childEnd = graph.SuccessorOffsets[item.Node + 1];
                for (int edge = childStart; edge < childEnd; edge++)
                {
                    int child = graph.Successors[edge];
                    if (--graph.RemainingPrerequisites[child] == 0)
                    {
                        graph.NodeStates[child] = 1;
                        lock (_graphQueueLock)
                        {
                            _graphQueue.Enqueue(new GraphWorkItem(graph, item.Generation, child));
                        }
                        readyCount++;
                    }
                }
            }

            Interlocked.Add(
                ref graph.AllocatedBytes,
                GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
            if (readyCount != 0)
            {
                WakeWorkers(readyCount);
            }
            finished = FinishGraphIfDone(graph, out completionSnapshot);
        }

        if (finished)
        {
            var previousCompletionScheduler = s_executingScheduler;
            int previousCompletionWorkerIndex = s_executingWorkerIndex;
            s_executingScheduler = this;
            s_executingWorkerIndex = workerIndex;
            try
            {
                RecordGraphCompletion(completionSnapshot);
                NotifyGraphFinished();
            }
            finally
            {
                s_executingScheduler = previousCompletionScheduler;
                s_executingWorkerIndex = previousCompletionWorkerIndex;
            }
        }
    }

    private bool FinishGraphIfDone(JobGraph graph, out GraphCompletionSnapshot snapshot)
    {
        if (graph.UnfinishedNodes != 0)
        {
            snapshot = default;
            return false;
        }

        graph.IsRunning = false;
        LastGraphAllocatedBytes = Volatile.Read(ref graph.AllocatedBytes);
        snapshot = new GraphCompletionSnapshot(
            graph.CompletedNodes,
            Faulted: graph.Fault is not null,
            Cancelled: graph.IsCancelled && graph.Fault is null);
        Monitor.PulseAll(graph.Sync);
        return true;
    }
#pragma warning restore AIBOU034

    private void NotifyGraphFinished()
    {
        lock (_graphsLock)
        {
            if (--_activeGraphs == 0)
            {
                _graphsDrained.Set();
            }
        }
    }

    private static void RecordGraphCompletion(GraphCompletionSnapshot snapshot) =>
        EngineDiagnostics.RecordJobGraphCompletion(snapshot.CompletedNodes, snapshot.Faulted, snapshot.Cancelled);

    private void WorkerLoop(int workerSlot)
    {
        var wake = _wakeEvents[workerSlot];
        int workerIndex = workerSlot + 1;
        long seenDispatchGeneration = 0;

        try
        {
            while (true)
            {
                wake.WaitOne();
                if (_stopWorkers)
                {
                    break;
                }
                Volatile.Write(ref _workerExecutionStates[workerSlot], 1);

                long dispatchGeneration = Volatile.Read(ref _workerDispatchGenerations[workerSlot]);
                if (dispatchGeneration != seenDispatchGeneration)
                {
                    seenDispatchGeneration = dispatchGeneration;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    s_executingScheduler = this;
                    s_executingWorkerIndex = workerIndex;
                    try
                    {
                        DrainChunks(workerIndex);
                    }
#pragma warning disable CA1031 // Capture any worker-job exception to rethrow on the dispatching thread without killing the worker.
                    catch (Exception ex)
                    {
                        Interlocked.CompareExchange(ref _firstException, ex, null);
                        Volatile.Write(ref _nextIndex, _totalItems);
                    }
#pragma warning restore CA1031
                    finally
                    {
                        s_executingScheduler = null;
                        s_executingWorkerIndex = 0;
                        Volatile.Write(ref _workerAllocDeltas[workerIndex], GC.GetAllocatedBytesForCurrentThread() - before);
                        if (Interlocked.Decrement(ref _activeWorkers) == 0)
                        {
                            _allDoneEvent.Set();
                        }
                    }
                }

                if (TryDequeueGraphNode(out GraphWorkItem graphItem))
                {
                    RunGraphNode(graphItem, workerIndex);
                }

                Volatile.Write(ref _workerExecutionStates[workerSlot], 0);
                if (!_stopWorkers && HasQueuedGraphNodes)
                {
                    WakeWorkers(1);
                }
            }
        }
        finally
        {
            _workerStopped[workerSlot].TrySetResult();
        }
    }

    private void DrainChunks(int workerIndex)
    {
        var body = _activeBody;
        if (body is null)
        {
            return;
        }

        int total = _totalItems;
        int batch = _batchSize;

        while (true)
        {
            int start = Interlocked.Add(ref _nextIndex, batch) - batch;
            if (start >= total)
            {
                break;
            }

            int end = System.Math.Min(start + batch, total);
            body(start, end, workerIndex);
        }
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (ReferenceEquals(s_executingScheduler, this))
        {
#pragma warning disable AIBOU014 // EnsureDisposeTask retains the shared join task; waiting here would deadlock the executing worker.
            _ = EnsureDisposeTask();
#pragma warning restore AIBOU014
            return;
        }
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Asynchronously stops all workers and releases scheduler resources.</summary>
    public ValueTask DisposeAsync() => new(EnsureDisposeTask());

    private Task EnsureDisposeTask()
    {
        lock (_disposeLock)
        {
            if (_disposeTask is not null)
            {
                return _disposeTask;
            }

            lock (_graphsLock)
            {
                _disposing = true;
            }
            _disposeTask = CompleteDisposeAsync();
            return _disposeTask;
        }
    }

    private async Task CompleteDisposeAsync()
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        _graphsDrained.Wait();
        lock (_dispatchLock)
        {
            _stopWorkers = true;
            for (int i = 0; i < _wakeEvents.Length; i++)
            {
                _wakeEvents[i].Set();
            }
        }

        await Task.WhenAll(_workerStoppedTasks).ConfigureAwait(false);
        lock (_dispatchLock)
        {
            for (int i = 0; i < _wakeEvents.Length; i++)
            {
                _wakeEvents[i].Dispose();
            }

            _allDoneEvent.Dispose();
            _graphsDrained.Dispose();
        }
    }

    private readonly record struct GraphWorkItem(JobGraph Graph, ulong Generation, int Node);
    private readonly record struct GraphCompletionSnapshot(int CompletedNodes, bool Faulted, bool Cancelled);
}
