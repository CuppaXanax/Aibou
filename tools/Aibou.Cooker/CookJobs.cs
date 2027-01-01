using System.Runtime.ExceptionServices;

namespace Aibou.Cooker;

/// <summary>Limits how many pieces of cooking work run at once across assets, textures and shaders.</summary>
internal sealed class CookJobs
{
    private readonly SemaphoreSlim _slots;

    public CookJobs(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        Count = count;
        _slots = new SemaphoreSlim(count, count);
    }

    /// <summary>Runs all work on the calling thread, in order.</summary>
    public static CookJobs Serial { get; } = new(1);

    public int Count { get; }

    /// <summary>Runs top-level work in a slot. The work can share its own pieces through <see cref="CreateQueue"/>.</summary>
    public async Task RunAsync(Func<Task> work, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(work, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>Runs every index, using free slots to help the caller, and throws the failure with the lowest index.</summary>
    public void For(int count, Action<int> body)
    {
        Queue queue = CreateQueue();
        for (int i = 0; i < count; i++)
        {
            int index = i;
            queue.Add(() => body(index));
        }

        queue.Complete();
    }

    /// <param name="maxWaiting">
    /// How much work can wait before its owner stops adding and helps. Raise it when most of the work is very quick,
    /// so the other cores don't run dry while the owner is busy with a slow piece.
    /// </param>
    public Queue CreateQueue(int? maxWaiting = null) => new(this, maxWaiting ?? Count * 3);

    /// <summary>
    /// Work added by one thread that already holds a slot. Free slots help with it, and the owner does whatever is left,
    /// so it always finishes even when every other slot is busy.
    /// </summary>
    internal sealed class Queue(CookJobs jobs, int maxWaiting)
    {
        private readonly Lock _lock = new();
        private readonly Queue<(long Order, Action Work)> _pending = new();
        private readonly List<Task> _helpers = [];
        private readonly CancellationTokenSource _ownerFinished = new();
        private long _nextOrder;
        private int _activeHelpers;
        private (long Order, Exception Error)? _failure;

        /// <summary>Queues work. The owner runs some itself once plenty is waiting, which also limits the memory held.</summary>
        public void Add(Action work)
        {
            bool ownerRunsOne;
            bool failed;
            lock (_lock)
            {
                _pending.Enqueue((_nextOrder++, work));
                failed = _failure is not null;
                ownerRunsOne = jobs.Count == 1 || _pending.Count > maxWaiting;
                if (!failed && _activeHelpers < jobs.Count - 1 && _activeHelpers < _pending.Count)
                {
                    _activeHelpers++;
                    _helpers.RemoveAll(static helper => helper.IsCompletedSuccessfully);
                    _helpers.Add(HelpAsync());
                }
            }

            if (failed)
            {
                Complete();
            }
            else if (ownerRunsOne)
            {
                RunNext(isHelper: false);
            }
        }

        /// <summary>Finishes all work and throws the failure that was queued first.</summary>
        public void Complete()
        {
            while (RunNext(isHelper: false))
            {
            }

            _ownerFinished.Cancel();
            Task.WaitAll(_helpers);
            if (_failure is { } failure)
            {
                ExceptionDispatchInfo.Throw(failure.Error);
            }
        }

        private async Task HelpAsync()
        {
            try
            {
                await jobs._slots.WaitAsync(_ownerFinished.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await Task.Run(() =>
                {
                    while (RunNext(isHelper: true))
                    {
                    }
                }).ConfigureAwait(false);
            }
            finally
            {
                jobs._slots.Release();
            }
        }

        private bool RunNext(bool isHelper)
        {
            (long Order, Action Work) item;
            lock (_lock)
            {
                // Work starts in order, so everything queued before a failure has already started and still gets to report.
                if (_failure is not null)
                {
                    _pending.Clear();
                }

                if (!_pending.TryDequeue(out item))
                {
                    if (isHelper)
                    {
                        _activeHelpers--;
                    }

                    return false;
                }
            }

            try
            {
                item.Work();
            }
            catch (Exception exception)
            {
                lock (_lock)
                {
                    if (_failure is null || item.Order < _failure.Value.Order)
                    {
                        _failure = (item.Order, exception);
                    }
                }
            }

            return true;
        }
    }
}
