namespace Aibou.Core.Time;

/// <summary>Owns scripts and their frame and cue waits until an entity or session retires.</summary>
public sealed class FrameScriptScope : IDisposable
{
    // Flow identity, never mutation authority, across ordinary asynchronous IO.
    private static readonly AsyncLocal<FrameScriptScope?> Ambient = new();
    internal static FrameScriptScope? Current => Ambient.Value;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<Task> _scripts = [];
    private readonly HashSet<FrameWaitQueue.Source> _waits = [];

    internal FrameScriptScope(ulong serial)
    {
        Serial = serial;
        Token = _lifetime.Token;
    }

    internal ulong Serial { get; }
    /// <summary>Gets the lifetime token passed to scripts.</summary>
    public CancellationToken Token { get; }

    /// <summary>Starts a script on the owner lane and retains its outcome for observation.</summary>
    public Task Start(Func<CancellationToken, ValueTask> script)
    {
        ArgumentNullException.ThrowIfNull(script);
        ObjectDisposedException.ThrowIf(Token.IsCancellationRequested, this);
        var previous = Current;
        Ambient.Value = this;
        try
        {
            var task = script(Token).AsTask();
            _scripts.Add(task);
            return task;
        }
        finally
        {
            Ambient.Value = previous;
        }
    }

    internal bool Track(FrameWaitQueue.Source source)
    {
        lock (_gate)
        {
            return !Token.IsCancellationRequested && _waits.Add(source);
        }
    }

    internal void Release(FrameWaitQueue.Source source)
    {
        lock (_gate)
        {
            _waits.Remove(source);
        }
    }

    /// <summary>Retires finished operations and propagates script faults on the owner lane.</summary>
    public void Observe()
    {
        for (int i = _scripts.Count - 1; i >= 0; i--)
        {
            var task = _scripts[i];
            if (task.IsCompleted)
            {
                _scripts.RemoveAt(i);
                if (task.Exception is { } fault)
                {
                    throw fault;
                }
            }
        }
    }

    /// <summary>Cancels owned waits without needing a subsequent tick.</summary>
    public void Dispose()
    {
        if (Token.IsCancellationRequested)
        {
            return;
        }
        _lifetime.Cancel();
        while (true)
        {
            FrameWaitQueue.Source source;
            ulong sequence;
            lock (_gate)
            {
                if (_waits.Count == 0)
                {
                    break;
                }
                using var iterator = _waits.GetEnumerator();
                iterator.MoveNext();
                source = iterator.Current;
                sequence = source.Sequence;
                _waits.Remove(source);
            }
            source.Cancel(sequence);
        }
        _lifetime.Dispose();
        Observe();
    }
}
