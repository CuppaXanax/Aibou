using System.Diagnostics;

namespace Aibou.Content;

internal sealed class ContentLoadScheduler : IDisposable
{
    private sealed class Waiter
    {
        internal readonly TaskCompletionSource Grant = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly ContentLoadPriority Priority;
        internal readonly long Sequence;
        internal readonly long EnqueuedTimestamp = Stopwatch.GetTimestamp();
        internal int State;
        internal Waiter(ContentLoadPriority priority, long sequence) => (Priority, Sequence) = (priority, sequence);
    }

    private readonly object _gate = new();
    private readonly PriorityQueue<Waiter, (int Priority, long Sequence)> _waiters = new();
    private readonly int _maxConcurrent;
    private readonly int _maxQueued;
    private readonly Action<TimeSpan> _recordQueueWait;
    private int _active;
    private int _queued;
    private long _sequence;
    private long _saturationCount;
    private bool _disposed;

    internal ContentLoadScheduler(int maxConcurrent, int maxQueued, Action<TimeSpan> recordQueueWait) =>
        (_maxConcurrent, _maxQueued, _recordQueueWait) = (maxConcurrent, maxQueued, recordQueueWait);

    internal int QueueDepth
    {
        get
        {
            lock (_gate)
            {
                return _queued;
            }
        }
    }
    internal long SaturationCount => Interlocked.Read(ref _saturationCount);

    internal async Task<T> RunAsync<T>(
        ContentLoadPriority priority,
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority));
        }

        Waiter? waiter = null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_active < _maxConcurrent && _queued == 0)
            {
                _active++;
            }
            else
            {
                if (_queued >= _maxQueued)
                {
                    Interlocked.Increment(ref _saturationCount);
                    ContentDiagnostics.QueueSaturation.Add(1);
                    ContentPipelineEventSource.Log.QueueSaturated(_queued, _maxQueued);
                    throw new InvalidOperationException($"The content load queue is full (capacity {_maxQueued}).");
                }
                waiter = new Waiter(priority, _sequence++);
                _waiters.Enqueue(waiter, ((int)priority, waiter.Sequence));
                _queued++;
                ContentDiagnostics.QueueDepth.Add(1);
            }
        }

        if (waiter is not null)
        {
            try
            { await waiter.Grant.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                Cancel(waiter);
                throw;
            }
            finally { _recordQueueWait(Stopwatch.GetElapsedTime(waiter.EnqueuedTimestamp)); }
        }

        try
        { return await work(cancellationToken).ConfigureAwait(false); }
        finally { Release(); }
    }

    private void Cancel(Waiter waiter)
    {
        lock (_gate)
        {
            if (waiter.State == 0)
            {
                waiter.State = 2;
                _queued--;
                ContentDiagnostics.QueueDepth.Add(-1);
                CompactWaitersLocked();
            }
            else if (waiter.State == 1)
            {
                waiter.State = 2;
                ReleaseLocked();
            }
        }
    }

    private void Release()
    {
        lock (_gate)
        {
            ReleaseLocked();
        }
    }

    private void ReleaseLocked()
    {
        while (_waiters.TryDequeue(out Waiter? waiter, out _) && waiter is not null)
        {
            if (waiter.State != 0)
            {
                continue;
            }

            waiter.State = 1;
            _queued--;
            ContentDiagnostics.QueueDepth.Add(-1);
            waiter.Grant.TrySetResult();
            return;
        }
        _active--;
    }

    private void CompactWaitersLocked()
    {
        if (_waiters.Count == 0)
        {
            return;
        }

        var waiting = _waiters.UnorderedItems
            .Where(item => item.Element.State == 0)
            .Select(item => (item.Element, item.Priority))
            .ToArray();
        _waiters.Clear();
        foreach (var (waiter, priority) in waiting)
        {
            _waiters.Enqueue(waiter, priority);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            while (_waiters.TryDequeue(out Waiter? waiter, out _))
            {
                if (waiter is null || waiter.State != 0)
                {
                    continue;
                }

                waiter.State = 2;
                _queued--;
                ContentDiagnostics.QueueDepth.Add(-1);
                waiter.Grant.TrySetException(new ObjectDisposedException(nameof(ContentLoadScheduler)));
            }
        }
    }
}
