using System.Threading.Tasks.Sources;
using Aibou.Core.Jobs;

namespace Aibou.Core.Time;

internal sealed class FrameWaitQueue
{
    internal enum Phase : byte { Begin, Fixed, End, Real, Cue, Shutdown }

    internal sealed class Source(FrameWaitQueue queue) : IValueTaskSource
    {
        private ManualResetValueTaskSourceCore<bool> _core;
        private int _completed;
        private bool _consumed;
        internal Phase Boundary;
        internal ulong Due;
        internal ulong Sequence;
        internal FrameScriptScope? Owner;
        internal CancellationToken Token;
        internal JobHandle Job;
        internal string? Cue;
        internal ulong Serial => Owner?.Serial ?? 0;
        internal ValueTask Task => new(this, _core.Version);

        internal void Cancel(ulong sequence) => queue.Cancel(this, sequence);

        internal void Publish(Exception? error)
        {
            if (Interlocked.CompareExchange(ref _completed, 1, 0) != 0)
            {
                return;
            }
            Owner?.Release(this);
            if (error is null)
            {
                _core.SetResult(true);
            }
            else
            {
                _core.SetException(error);
            }
        }

        public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
            _core.OnCompleted(continuation, state, token, flags & ~ValueTaskSourceOnCompletedFlags.UseSchedulingContext);

        public void GetResult(short token)
        {
            lock (queue._gate)
            {
                if (_consumed || _core.GetStatus(token) == ValueTaskSourceStatus.Pending)
                {
                    throw new InvalidOperationException("A frame wait must be complete and consumed exactly once.");
                }
                _consumed = true;
            }
            try
            {
                _core.GetResult(token);
            }
            finally
            {
                lock (queue._gate)
                {
                    Owner = null;
                    Job = default;
                    Cue = null;
                    Token = default;
                    _core.Reset();
                    _completed = 0;
                    _consumed = false;
                    queue._pool.Push(this);
                }
            }
        }
    }

    private readonly Lock _gate = new();
    private readonly Stack<Source> _pool = new();
    private readonly List<Source> _pending = [];
    private readonly List<Source> _ready = [];
    private volatile bool _closed;
    private bool _draining;
    private ulong _sequence;

    internal ValueTask Add(Phase phase, ulong due, CancellationToken token, JobHandle job = default, string? cue = null)
    {
        lock (_gate)
        {
            var owner = FrameScriptScope.Current;
            if (_closed || token.IsCancellationRequested || owner?.Token.IsCancellationRequested == true)
            {
                return ValueTask.FromCanceled(token.IsCancellationRequested ? token : new CancellationToken(canceled: true));
            }
            var source = _pool.TryPop(out var pooled) ? pooled : new Source(this);
            source.Boundary = phase;
            source.Due = due;
            source.Sequence = ++_sequence;
            source.Job = job;
            source.Token = token;
            source.Owner = owner;
            source.Cue = cue;
            if (owner?.Track(source) == false)
            {
                return ValueTask.FromCanceled(owner.Token);
            }
            _pending.Add(source);
            return source.Task;
        }
    }

    private void Cancel(Source source, ulong sequence)
    {
        lock (_gate)
        {
            if (source.Sequence != sequence || !_pending.Remove(source))
            {
                // Detached snapshot entries are checked again immediately before dispatch.
                return;
            }
        }
        source.Publish(new OperationCanceledException(source.Token));
    }

    internal void Drain(Phase phase, ulong now, string? cue = null, bool retire = false)
    {
        lock (_gate)
        {
            if (phase == Phase.Shutdown)
            {
                _closed = true;
                if (_draining)
                {
                    return;
                }
            }
            if (_draining)
            {
                throw new InvalidOperationException("Frame boundaries cannot be pumped recursively.");
            }
            _draining = true;
            int keep = 0;
            foreach (var source in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pending))
            {
                if (_closed || source.Token.IsCancellationRequested ||
                    (source.Boundary == phase && source.Due <= now && (retire || source.Cue == cue)))
                {
                    _ready.Add(source);
                }
                else
                {
                    _pending[keep++] = source;
                }
            }
            _pending.RemoveRange(keep, _pending.Count - keep);
        }
        try
        {
            _ready.Sort(static (a, b) =>
            {
                int order = a.Due.CompareTo(b.Due);
                if (order == 0)
                {
                    order = a.Serial.CompareTo(b.Serial);
                }
                return order == 0 ? a.Sequence.CompareTo(b.Sequence) : order;
            });
            foreach (var source in _ready)
            {
                Exception? error = null;
                if (_closed || retire || source.Token.IsCancellationRequested || source.Owner?.Token.IsCancellationRequested == true)
                {
                    error = new OperationCanceledException(source.Token);
                }
                else if (source.Job.Owner is { } scheduler)
                {
                    try
                    {
                        scheduler.Complete(source.Job);
                    }
#pragma warning disable CA1031 // The awaiter owns the fence outcome.
                    catch (Exception ex)
                    {
                        error = ex;
                    }
#pragma warning restore CA1031
                }
                source.Publish(error);
            }
        }
        finally
        {
            _ready.Clear();
            bool close;
            lock (_gate)
            {
                _draining = false;
                close = _closed && _pending.Count != 0;
            }
            if (close)
            {
                Drain(Phase.Shutdown, 0);
            }
        }
    }
}
