namespace Aibou.ShaderToy.Compiler;

/// <summary>Single owner/context. At most one compile and one replaceable pending document.
/// A compiler may finish after cancellation; only matching revisions are published.</summary>
public sealed class EditQueue<T>(Func<string, CancellationToken, Task<T>> prepare, Action<T> publish,
    Action<Exception> fail, TimeSpan debounce, Action<T>? discard = null) : IAsyncDisposable
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2213",
        Justification = "The pump owns each cancellation source, disposes it in finally and is awaited on shutdown.")]
    private CancellationTokenSource? _active;
    private string? _pending;
    private Task _pump = Task.CompletedTask;
    private bool _disposed;

    public long Revision { get; private set; }
    public Task Completion => _pump;

    public void Submit(string text)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Revision++;
        _pending = text;
        if (_active is null)
        {
            _pump = PumpAsync();
        }
        else
        {
            _active.Cancel();
        }
    }

    private async Task PumpAsync()
    {
        while (_pending is { } text)
        {
            _pending = null;
            long revision = Revision;
            var stop = _active = new CancellationTokenSource();
            try
            {
                await Task.Delay(debounce, stop.Token);
                var value = await prepare(text, stop.Token);
                if (Revision == revision && !_disposed)
                {
                    publish(value);
                }
                else
                {
                    discard?.Invoke(value);
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // The next revision replaces both successful and failed obsolete work.
            }
            catch (Exception error)
            {
                if (Revision == revision && !_disposed)
                {
                    fail(error);
                }
            }
            finally
            {
                _active.Dispose();
                _active = null;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _pending = null;
        _active?.Cancel();
        await _pump;
    }
}
