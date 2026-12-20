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
    private readonly AutoResetEvent _allDoneEvent = new(false);
    private readonly long[] _workerAllocDeltas;
    private readonly TaskCompletionSource[] _workerStopped;
    private readonly Task[] _workerStoppedTasks;
    private readonly object _disposeLock = new();
    private volatile bool _disposing;
    private volatile bool _stopWorkers;
    private Task? _disposeTask;

    private JobRangeDelegate? _activeBody;
    private Exception? _firstException;
    private int _totalItems;
    private int _batchSize;
    private int _nextIndex;
    private int _activeWorkers;
    private ulong _dispatchGeneration;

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
            Volatile.Write(ref _activeWorkers, _workers.Length);

            gen = Interlocked.Increment(ref _dispatchGeneration);
            for (int i = 0; i < _wakeEvents.Length; i++)
            {
                _wakeEvents[i].Set();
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

    private void WorkerLoop(int workerSlot)
    {
        var wake = _wakeEvents[workerSlot];
        int workerIndex = workerSlot + 1;

        try
        {
            while (true)
            {
                wake.WaitOne();
                if (_stopWorkers)
                {
                    break;
                }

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

            _disposing = true;
            _disposeTask = CompleteDisposeAsync();
            return _disposeTask;
        }
    }

    private async Task CompleteDisposeAsync()
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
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
        }
    }
}
