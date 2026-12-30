using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Jobs;

/// <summary>Persistent workers sharing ready graph nodes and independent parallel range batches.</summary>
public sealed class JobScheduler : IDisposable, IAsyncDisposable
{
    private sealed class Batch
    {
        internal JobRangeDelegate? Body;
        internal int Total, Size, Participants;
        internal long Next, WorkerBytes;
        internal Exception? Fault;
        internal object? Context;
    }

    private readonly record struct Node(JobGraph Graph, int Index);
    private readonly record struct Execution(JobScheduler Scheduler, int Index, bool Range, bool Background);

#pragma warning disable AIBOU012 // Restored at callback exit, never flows through an async suspension.
    [ThreadStatic] private static Execution s_execution;
    [ThreadStatic] internal static object? RangeContext;
    [ThreadStatic] internal static int ChunkStart;
#pragma warning restore AIBOU012

    private readonly object _gate = new();
    private readonly struct GateLease(object gate) : IDisposable
    {
        public void Dispose() => Monitor.Exit(gate);
    }

    // Monitor's contended wait path can lazily allocate a per-thread event.
    // Contend only for the short state transition, never for a callback.
    private GateLease EnterGate()
    {
        while (!Monitor.TryEnter(_gate))
        {
            Thread.SpinWait(16);
        }
        return new(_gate);
    }
    private readonly List<Node> _frame = new(256);
    private readonly List<Node> _background = new(256);
    private readonly Batch[] _batches;
    private readonly TaskCompletionSource[] _stopped;
    private readonly Task _completion;
    private readonly int _backgroundLimit;
    private int _busyBackground, _active;
    private long _generation;
    private bool _disposing;

    /// <summary>Gets the number of persistent workers.</summary>
    public int WorkerCount => _stopped.Length;
    /// <summary>Gets the concurrency including the submitting thread.</summary>
    public int TotalConcurrency => WorkerCount + 1;
    /// <summary>Gets the last top-level dispatch's managed allocation count.</summary>
    public long LastDispatchAllocatedBytes => LastDispatchMainThreadAllocatedBytes + LastDispatchWorkerAllocatedBytes;
    /// <summary>Gets allocations by the dispatch caller.</summary>
    public long LastDispatchMainThreadAllocatedBytes { get; private set; }
    /// <summary>Gets allocations by participating workers.</summary>
    public long LastDispatchWorkerAllocatedBytes { get; private set; }
    /// <summary>Gets allocations in callbacks of the last completed graph.</summary>
    public long LastGraphAllocatedBytes { get; private set; }
    /// <summary>Reports whether the caller is executing one of this scheduler's jobs.</summary>
    public bool IsExecutingOnCurrentThread => ReferenceEquals(s_execution.Scheduler, this);
    internal static bool InJob => s_execution.Scheduler is not null;
    internal static bool InRange => s_execution.Range;

    /// <summary>Creates a pool; zero workers selects cooperative execution.</summary>
    public JobScheduler(int? workerCount = null)
    {
        const int browserWorkerLimit = 2;
        int count = workerCount ?? (OperatingSystem.IsBrowser()
            ? System.Math.Clamp(Environment.ProcessorCount - 1, 0, browserWorkerLimit)
            : System.Math.Max(1, Environment.ProcessorCount - 1));
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        _backgroundLimit = System.Math.Max(1, count - 2);
        _batches = new Batch[count + 1];
        for (int i = 0; i < _batches.Length; i++)
        {
            _batches[i] = new Batch();
        }
        _stopped = new TaskCompletionSource[count];
        var tasks = new Task[count + 1];
        tasks[count] = _drained.Task;
        for (int i = 0; i < count; i++)
        {
            int slot = i;
            _stopped[i] = new(TaskCreationOptions.RunContinuationsAsynchronously);
            tasks[i] = _stopped[i].Task;
            new Thread(() => WorkerLoop(slot)) { IsBackground = true, Name = $"Aibou.JobWorker.{i + 1}" }.Start();
        }
        _completion = count == 0 ? _drained.Task : Task.WhenAll(tasks);
    }

    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Runs contiguous chunks and joins only this batch. Range recursion stays inline.</summary>
    public JobHandle DispatchParallelFor(int totalItems, int batchSize, JobRangeDelegate body, int adaptiveInlineThreshold = 16384)
    {
        ArgumentNullException.ThrowIfNull(body);
        bool nested = IsExecutingOnCurrentThread;
        int index = nested ? s_execution.Index : 0;
        Batch? batch = null;
        ulong generation = 0;
        using (EnterGate())
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (totalItems <= 0)
            {
                if (!nested)
                {
                    LastDispatchMainThreadAllocatedBytes = LastDispatchWorkerAllocatedBytes = 0;
                }
                return JobHandle.Completed;
            }
            _active++;
            if (WorkerCount != 0 && totalItems >= adaptiveInlineThreshold && !InRange && !s_execution.Background)
            {
                foreach (var candidate in _batches)
                {
                    if (candidate.Body is null)
                    {
                        batch = candidate;
                        batch.Body = body;
                        batch.Context = RangeContext;
                        batch.Total = totalItems;
                        batch.Size = System.Math.Max(1, batchSize);
                        batch.Next = batch.WorkerBytes = 0;
                        batch.Participants = 0;
                        batch.Fault = null;
                        generation = unchecked((ulong)Interlocked.Increment(ref _generation));
                        Monitor.PulseAll(_gate);
                        break;
                    }
                }
            }
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        long waitStart = 0;
        Exception? fault = null;
        var prior = s_execution;
        int priorChunk = ChunkStart;
        s_execution = new(this, index, true, prior.Background);
        try
        {
            if (batch is null)
            {
                // Preserve chunk boundaries for deterministic world output even on single-threaded hosts.
                int size = RangeContext is not null && !prior.Range && totalItems >= adaptiveInlineThreshold
                    ? System.Math.Max(1, batchSize) : totalItems;
                for (long start = 0; start < totalItems; start += size)
                {
                    ChunkStart = prior.Range ? priorChunk : (int)start;
                    body((int)start, (int)System.Math.Min(start + size, totalItems), index);
                }
            }
            else
            {
                Drain(batch, index);
            }
        }
        finally
        {
            s_execution = prior;
            ChunkStart = priorChunk;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            waitStart = EngineDiagnostics.JobWaitDurationMs.Enabled ? Stopwatch.GetTimestamp() : 0;
            using (EnterGate())
            {
                if (batch is not null)
                {
                    while (batch.Participants != 0)
                    {
                        YieldGate();
                    }
                    fault = batch.Fault;
                    batch.Context = batch.Body = null;
                }
                if (!nested)
                {
                    LastDispatchMainThreadAllocatedBytes = bytes;
                    LastDispatchWorkerAllocatedBytes = batch?.WorkerBytes ?? 0;
                }
                FinishOperation();
            }
        }
        EngineDiagnostics.RecordJobDispatch(waitStart == 0 ? null : Stopwatch.GetElapsedTime(waitStart).TotalMilliseconds);
        if (fault is not null)
        {
            ExceptionDispatchInfo.Throw(fault);
        }
        return new JobHandle(generation);
    }

    private static void Drain(Batch batch, int index)
    {
        try
        {
            long start;
            while ((start = Interlocked.Add(ref batch.Next, batch.Size) - batch.Size) < batch.Total)
            {
                ChunkStart = (int)start;
                batch.Body!((int)start, (int)System.Math.Min(start + batch.Size, batch.Total), index);
            }
        }
#pragma warning disable CA1031 // Rethrown by the owner after all participants leave.
        catch (Exception ex)
        {
            Interlocked.CompareExchange(ref batch.Fault, ex, null);
            Interlocked.Exchange(ref batch.Next, batch.Total);
        }
#pragma warning restore CA1031
    }

    /// <summary>Submits a frame graph.</summary>
    public JobHandle Execute(JobGraph graph) => Execute(graph, JobPriority.Frame);

    /// <summary>Submits a reusable graph at the given priority.</summary>
    public JobHandle Execute(JobGraph graph, JobPriority priority)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((byte)priority, (byte)JobPriority.Background);
        JobHandle handle;
        using (EnterGate())
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
#pragma warning disable AIBOU034 // A compiled graph may migrate between pools only between executions.
            lock (graph.Sync)
            {
                if (graph.IsRunning)
                {
                    throw new InvalidOperationException("A compiled graph cannot execute concurrently with itself.");
                }
                graph.Owner = this;
                graph.Generation = unchecked((ulong)Interlocked.Increment(ref _generation));
                graph.Priority = priority;
                graph.StopRequested = graph.IsCancelled = false;
                graph.Fault = null;
                graph.CompletedNodes = 0;
                graph.AllocatedBytes = 0;
                graph.UnfinishedNodes = graph.NodeCount;
                graph.IsRunning = graph.NodeCount != 0;
                handle = new(graph.Generation, graph, this);
            }
#pragma warning restore AIBOU034
            if (graph.NodeCount != 0)
            {
                _active++;
                graph.InitialPrerequisiteCounts.CopyTo(graph.RemainingPrerequisites, 0);
                var queue = QueueFor(graph);
                for (int i = 0; i < graph.NodeCount; i++)
                {
                    if (graph.RemainingPrerequisites[i] == 0)
                    {
                        queue.Add(new(graph, i));
                    }
                }
                Monitor.PulseAll(_gate);
            }
        }
        if (graph.NodeCount == 0)
        {
            LastGraphAllocatedBytes = 0;
            EngineDiagnostics.RecordJobGraphCompletion(0, faulted: false, cancelled: false);
        }
        else if (WorkerCount == 0 && priority == JobPriority.Frame)
        {
            Join(handle, propagate: false);
        }
        return handle;
    }

    private List<Node> QueueFor(JobGraph graph) => graph.Priority == JobPriority.Frame ? _frame : _background;

    /// <summary>Runs whole background nodes until the cooperative time budget expires.</summary>
    public int PumpBackground(TimeSpan budget)
    {
        if (IsExecutingOnCurrentThread)
        {
            throw new InvalidOperationException("A job cannot pump unrelated background work.");
        }
        long start = Stopwatch.GetTimestamp();
        int count = 0;
        while (Stopwatch.GetElapsedTime(start) < budget)
        {
            Node node;
            using (EnterGate())
            {
                ObjectDisposedException.ThrowIf(_disposing, this);
                if (_busyBackground >= _backgroundLimit || !Take(_background, null, out node))
                {
                    break;
                }
                _busyBackground++;
            }
            Run(node, 0);
            count++;
        }
        return count;
    }

    private void YieldGate()
    {
        Monitor.Exit(_gate);
        Thread.Yield();
        while (!Monitor.TryEnter(_gate))
        {
            Thread.SpinWait(16);
        }
    }

    private bool Take(List<Node> queue, JobGraph? target, out Node node, bool discard = false)
    {
        for (int i = 0; i < queue.Count; i++)
        {
            // A helper substitutes for a worker, preserving the graph's concurrency
            // contract. A single-worker pool still admits one independent helper.
            if (!discard && queue[i].Graph.RunningNodes >= System.Math.Max(2, WorkerCount))
            {
                continue;
            }
            if (target is null || ReferenceEquals(queue[i].Graph, target))
            {
                node = queue[i];
                queue.RemoveAt(i);
                if (!discard)
                {
                    node.Graph.RunningNodes++;
                }
                return true;
            }
        }
        node = default;
        return false;
    }

    /// <summary>Joins the target graph, helping only its ready frame nodes.</summary>
    public void Complete(JobHandle handle)
    {
        if (!handle.IsValid || handle.Graph is null)
        {
            return;
        }
        long start = EngineDiagnostics.JobWaitDurationMs.Enabled ? Stopwatch.GetTimestamp() : 0;
        Join(handle, propagate: true);
        EngineDiagnostics.RecordJobDispatch(start == 0 ? null : Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    private void Join(JobHandle handle, bool propagate)
    {
        ExceptionDispatchInfo? fault;
        bool cancelled;
        while (true)
        {
            Node node;
            using (EnterGate())
            {
                JobGraph graph = Validate(handle);
                if (!graph.IsRunning)
                {
                    fault = graph.Fault;
                    cancelled = graph.IsCancelled;
                    break;
                }
                if (propagate && IsExecutingOnCurrentThread)
                {
                    throw new InvalidOperationException("Cannot join a graph from a callback on the same pool.");
                }
                if (graph.Priority == JobPriority.Background && WorkerCount == 0)
                {
                    throw new InvalidOperationException("Pump background jobs before joining on a cooperative host.");
                }
                if (graph.Priority == JobPriority.Background || !Take(_frame, graph, out node))
                {
                    YieldGate();
                    continue;
                }
            }
            Run(node, 0);
        }
        if (propagate)
        {
            fault?.Throw();
            if (cancelled)
            {
                throw new OperationCanceledException("The scheduled job graph was cancelled.");
            }
        }
    }

    private JobGraph Validate(JobHandle handle)
    {
        if (!ReferenceEquals(handle.Owner, this))
        {
            throw new ArgumentException("The job fence belongs to a different scheduler.", nameof(handle));
        }
        var graph = handle.Graph!;
        if (!ReferenceEquals(graph.Owner, this) || graph.Generation != handle.Generation)
        {
            throw new InvalidOperationException("The job fence is stale; its graph has been reused.");
        }
        return graph;
    }

    /// <summary>Checks completion without propagating faults.</summary>
    public bool IsCompleted(JobHandle handle)
    {
        using (EnterGate())
        {
            return !handle.IsValid || handle.Graph is null || !Validate(handle).IsRunning;
        }
    }

    /// <summary>Cancels queued nodes without interrupting running callbacks.</summary>
    public void Cancel(JobHandle handle)
    {
        if (!handle.IsValid || handle.Graph is null)
        {
            return;
        }
        int completed;
        using (EnterGate())
        {
            var graph = Validate(handle);
            if (!graph.IsRunning || graph.StopRequested)
            {
                return;
            }
            graph.IsCancelled = true;
            Stop(graph);
            completed = graph.CompletedNodes;
            if (!Finish(graph))
            {
                return;
            }
        }
        EngineDiagnostics.RecordJobGraphCompletion(completed, faulted: false, cancelled: true);
    }

    private void Stop(JobGraph graph)
    {
        graph.StopRequested = true;
        var queue = QueueFor(graph);
        while (Take(queue, graph, out _, discard: true)) { }
    }

    private void Run(Node node, int index)
    {
        var graph = node.Graph;
        var prior = s_execution;
        var context = RangeContext;
        RangeContext = null;
        s_execution = new(this, index, false, graph.Priority == JobPriority.Background);
        try
        {
            ExceptionDispatchInfo? fault = null;
            long before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                graph.Callbacks[node.Index]();
            }
#pragma warning disable CA1031 // The fence rethrows callback failures.
            catch (Exception ex)
            {
                fault = ExceptionDispatchInfo.Capture(ex);
            }
#pragma warning restore CA1031
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            int completed;
            bool cancelled, faulted;
            using (EnterGate())
            {
                graph.AllocatedBytes += bytes;
                graph.RunningNodes--;
                if (graph.Priority == JobPriority.Background)
                {
                    _busyBackground--;
                    if (_disposing && WorkerCount == 0 && graph.UnfinishedNodes > 1)
                    {
                        graph.IsCancelled = true;
                        Stop(graph);
                    }
                }
                graph.UnfinishedNodes--;
                completed = ++graph.CompletedNodes;
                if (fault is not null)
                {
                    graph.Fault ??= fault;
                    Stop(graph);
                }
                if (!graph.StopRequested)
                {
                    for (int e = graph.SuccessorOffsets[node.Index]; e < graph.SuccessorOffsets[node.Index + 1]; e++)
                    {
                        int child = graph.Successors[e];
                        if (--graph.RemainingPrerequisites[child] == 0)
                        {
                            QueueFor(graph).Add(new(graph, child));
                        }
                    }
                }
                faulted = graph.Fault is not null;
                cancelled = graph.IsCancelled && !faulted;
                Monitor.PulseAll(_gate);
                if (!Finish(graph))
                {
                    return;
                }
            }
            EngineDiagnostics.RecordJobGraphCompletion(completed, faulted, cancelled);
        }
        finally
        {
            s_execution = prior;
            RangeContext = context;
        }
    }

    private bool Finish(JobGraph graph)
    {
        if (graph.RunningNodes != 0 || (!graph.StopRequested && graph.UnfinishedNodes != 0))
        {
            return false;
        }
        LastGraphAllocatedBytes = graph.AllocatedBytes;
#pragma warning disable AIBOU034 // Release ownership for another scheduler.
        lock (graph.Sync)
        {
            graph.IsRunning = false;
        }
#pragma warning restore AIBOU034
        FinishOperation();
        return true;
    }

    private void FinishOperation()
    {
        if (--_active == 0 && _disposing)
        {
            _drained.TrySetResult();
        }
        Monitor.PulseAll(_gate);
    }

    private void WorkerLoop(int slot)
    {
        try
        {
            while (true)
            {
                Batch? batch = null;
                Node node = default;
                using (EnterGate())
                {
                    if (_disposing && _active == 0)
                    {
                        return;
                    }
                    foreach (var candidate in _batches)
                    {
                        if (candidate.Body is not null && Volatile.Read(ref candidate.Next) < candidate.Total)
                        {
                            batch = candidate;
                            batch.Participants++;
                            break;
                        }
                    }
                    if (batch is null && !Take(_frame, null, out node))
                    {
                        if (_busyBackground >= _backgroundLimit || !Take(_background, null, out node))
                        {
                            Monitor.Wait(_gate);
                            continue;
                        }
                        _busyBackground++;
                    }
                }
                if (batch is null)
                {
                    Run(node, slot + 1);
                    continue;
                }
                s_execution = new(this, slot + 1, Range: true, Background: false);
                RangeContext = batch.Context;
                long before = GC.GetAllocatedBytesForCurrentThread();
                Drain(batch, slot + 1);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                RangeContext = null;
                s_execution = default;
                using (EnterGate())
                {
                    batch.WorkerBytes += bytes;
                    if (--batch.Participants == 0)
                    {
                        Monitor.PulseAll(_gate);
                    }
                }
            }
        }
        finally
        {
            _stopped[slot].TrySetResult();
        }
    }

    /// <summary>Stops accepting submissions and waits for accepted work unless called from a callback.</summary>
    public void Dispose()
    {
        var disposal = DisposeAsync();
        if (!IsExecutingOnCurrentThread)
        {
            disposal.AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>Drains accepted work and retires the persistent workers.</summary>
    public ValueTask DisposeAsync()
    {
        using (EnterGate())
        {
            _disposing = true;
            if (WorkerCount == 0)
            {
                while (_background.Count != 0)
                {
                    var graph = _background[0].Graph;
                    graph.IsCancelled = true;
                    Stop(graph);
                    Finish(graph);
                }
            }
            if (_active == 0)
            {
                _drained.TrySetResult();
            }
            Monitor.PulseAll(_gate);
        }
        return new(_completion);
    }
}
