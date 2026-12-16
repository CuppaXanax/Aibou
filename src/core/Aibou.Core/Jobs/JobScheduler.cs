using System.Runtime.ExceptionServices;
using System.Threading;

namespace Aibou.Core.Jobs;

/// <summary>
/// Provides a persistent, statically provisioned worker-thread pool for parallel range execution with adaptive inline fallback and zero steady-state managed allocations across all threads.
/// </summary>
public sealed class JobScheduler : IDisposable
{
    [ThreadStatic]
    private static JobScheduler? s_executingScheduler;

    [ThreadStatic]
    private static int s_executingWorkerIndex;

    private readonly Lock _dispatchLock = new();
    private readonly Thread[] _workers;
    private readonly AutoResetEvent[] _wakeEvents;
    private readonly AutoResetEvent _allDoneEvent = new(false);
    private readonly long[] _workerAllocDeltas;
    private volatile bool _disposing;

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
        int defaultCount = OperatingSystem.IsBrowser()
            ? (Environment.ProcessorCount > 1 ? System.Math.Clamp(Environment.ProcessorCount - 1, 1, 2) : 0)
            : System.Math.Max(1, Environment.ProcessorCount - 1);
        int count = workerCount ?? defaultCount;
        _workers = new Thread[count];
        _wakeEvents = new AutoResetEvent[count];
        _workerAllocDeltas = new long[count + 1];

        for (int i = 0; i < count; i++)
        {
            _wakeEvents[i] = new AutoResetEvent(false);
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

        if (_workers.Length == 0 || totalItems < adaptiveInlineThreshold)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            body(0, totalItems, 0);
            LastDispatchMainThreadAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            LastDispatchWorkerAllocatedBytes = 0;
            LastDispatchAllocatedBytes = LastDispatchMainThreadAllocatedBytes;
            return JobHandle.Completed;
        }

        lock (_dispatchLock)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);

            _activeBody = body;
            _firstException = null;
            _totalItems = totalItems;
            _batchSize = System.Math.Max(1, batchSize);
            Volatile.Write(ref _nextIndex, 0);
            Volatile.Write(ref _activeWorkers, _workers.Length);

            ulong gen = Interlocked.Increment(ref _dispatchGeneration);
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
            _allDoneEvent.WaitOne();

            LastDispatchMainThreadAllocatedBytes = Volatile.Read(ref _workerAllocDeltas[0]);
            long workerAlloc = 0;
            for (int i = 1; i < _workerAllocDeltas.Length; i++)
            {
                workerAlloc += Volatile.Read(ref _workerAllocDeltas[i]);
            }
            LastDispatchWorkerAllocatedBytes = workerAlloc;
            LastDispatchAllocatedBytes = LastDispatchMainThreadAllocatedBytes + workerAlloc;
            _activeBody = null;

            Exception? fault = _firstException;
            _firstException = null;
            if (fault is not null)
            {
                ExceptionDispatchInfo.Throw(fault);
            }

            return new JobHandle(gen);
        }
    }

    private void WorkerLoop(int workerSlot)
    {
        var wake = _wakeEvents[workerSlot];
        int workerIndex = workerSlot + 1;

        while (true)
        {
            wake.WaitOne();
            if (_disposing) break;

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

    private void DrainChunks(int workerIndex)
    {
        var body = _activeBody;
        if (body is null) return;

        int total = _totalItems;
        int batch = _batchSize;

        while (true)
        {
            int start = Interlocked.Add(ref _nextIndex, batch) - batch;
            if (start >= total) break;
            int end = System.Math.Min(start + batch, total);
            body(start, end, workerIndex);
        }
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (_disposing) return;
        _disposing = true;
        for (int i = 0; i < _wakeEvents.Length; i++)
        {
            _wakeEvents[i].Set();
        }
        for (int i = 0; i < _workers.Length; i++)
        {
            _workers[i].Join(500);
            _wakeEvents[i].Dispose();
        }
        _allDoneEvent.Dispose();
    }
}
