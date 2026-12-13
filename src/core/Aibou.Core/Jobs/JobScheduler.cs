using System.Threading;

namespace Aibou.Core.Jobs;

/// <summary>
/// Provides a persistent, statically provisioned worker-thread pool for parallel range execution with adaptive inline fallback and zero steady-state managed allocations across all threads.
/// </summary>
public sealed class JobScheduler : IDisposable
{
    private readonly Thread[] _workers;
    private readonly AutoResetEvent[] _wakeEvents;
    private readonly AutoResetEvent _allDoneEvent = new(false);
    private readonly long[] _workerAllocDeltas;
    private volatile bool _disposing;

    private JobRangeDelegate? _activeBody;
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
        if (totalItems <= 0)
        {
            LastDispatchAllocatedBytes = 0;
            return JobHandle.Completed;
        }

        if (_workers.Length == 0 || totalItems < adaptiveInlineThreshold)
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            body(0, totalItems, 0);
            LastDispatchAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
            return JobHandle.Completed;
        }

        _activeBody = body;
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
        DrainChunks(workerIndex: 0);
        _workerAllocDeltas[0] = GC.GetAllocatedBytesForCurrentThread() - mainBefore;

        // Wait via kernel event signaled by the last worker (no Thread.Sleep(1) 15.6ms penalty)
        _allDoneEvent.WaitOne();

        long totalAlloc = 0;
        for (int i = 0; i < _workerAllocDeltas.Length; i++)
        {
            totalAlloc += Volatile.Read(ref _workerAllocDeltas[i]);
        }
        LastDispatchAllocatedBytes = totalAlloc;
        _activeBody = null;
        return new JobHandle(gen);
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
            DrainChunks(workerIndex);
            Volatile.Write(ref _workerAllocDeltas[workerIndex], GC.GetAllocatedBytesForCurrentThread() - before);
            if (Interlocked.Decrement(ref _activeWorkers) == 0)
            {
                _allDoneEvent.Set();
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
