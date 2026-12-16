namespace Aibou.Core.Hosting;

internal sealed class AibouServiceProvider(
    Dictionary<Type, List<Func<IAibouServiceProvider, object>>> factories,
    HashSet<object> borrowed) : IAibouServiceProvider, IDisposable, IAsyncDisposable
{
    private readonly Dictionary<Delegate, object> _instances = new(ReferenceEqualityComparer.Instance);
    private readonly List<Delegate> _path = [];
    private readonly List<Type> _types = [];
    private readonly HashSet<object> _tracked = new(ReferenceEqualityComparer.Instance);
    private readonly List<object> _owned = [];
    private readonly object _gate = new();
    private int _resolutionOwnerThread;
    private int _resolutionDepth;
    private bool _disposed;

    public T GetRequiredService<T>() where T : class =>
        GetService<T>() ?? throw new InvalidOperationException($"Required service '{typeof(T).FullName}' is not registered.");

    public T? GetService<T>() where T : class
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return factories.TryGetValue(typeof(T), out var registrations)
            ? (T)Resolve(registrations[^1], typeof(T)) : null;
    }

    public IReadOnlyList<T> GetServices<T>() where T : class
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!factories.TryGetValue(typeof(T), out var registrations)) return [];
        var result = new T[registrations.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = (T)Resolve(registrations[i], typeof(T));
        return result;
    }

    internal object Resolve(Func<IAibouServiceProvider, object> factory, Type serviceType)
    {
        EnterResolution();
        try
        {
            if (_instances.TryGetValue(factory, out object? cached)) return cached;
            if (_path.Contains(factory, ReferenceEqualityComparer.Instance))
                throw new InvalidOperationException($"Cyclic service dependency: {string.Join(" -> ", _types.Append(serviceType).Select(t => t.FullName))}.");
            _path.Add(factory);
            _types.Add(serviceType);
            try
            {
                object value = factory(this) ?? throw new InvalidOperationException($"Null result for '{serviceType}'.");
                if (value is IDisposable or IAsyncDisposable && !borrowed.Contains(value) && _tracked.Add(value))
                    _owned.Add(value);
                _instances.Add(factory, value);
                return value;
            }
            finally
            {
                _path.RemoveAt(_path.Count - 1);
                _types.RemoveAt(_types.Count - 1);
            }
        }
        finally
        {
            ExitResolution();
        }
    }

    private void EnterResolution()
    {
        int threadId = Environment.CurrentManagedThreadId;
        lock (_gate)
        {
            while (_resolutionOwnerThread != 0 && _resolutionOwnerThread != threadId)
                Monitor.Wait(_gate);
            ObjectDisposedException.ThrowIf(_disposed, this);
            _resolutionOwnerThread = threadId;
            _resolutionDepth++;
        }
    }

    private void ExitResolution()
    {
        lock (_gate)
        {
            if (--_resolutionDepth == 0)
            {
                _resolutionOwnerThread = 0;
                Monitor.PulseAll(_gate);
            }
        }
    }

    public void Dispose() => ReleaseAsync(false).AsTask().GetAwaiter().GetResult();
    public ValueTask DisposeAsync() => ReleaseAsync(true);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031", Justification = "Release all independent resources before propagating cleanup failures.")]
    private async ValueTask ReleaseAsync(bool asynchronous)
    {
        lock (_gate)
        {
            int threadId = Environment.CurrentManagedThreadId;
            while (_resolutionOwnerThread != 0 && _resolutionOwnerThread != threadId)
                Monitor.Wait(_gate);
            if (_disposed) return;
            _disposed = true;
        }
        List<Exception>? failures = null;
        for (int i = _owned.Count - 1; i >= 0; i--)
        {
            object value = _owned[i];
            try
            {
                if (value is IAsyncDisposable asyncDisposable && (asynchronous || value is not IDisposable))
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else
                    ((IDisposable)value).Dispose();
            }
            catch (Exception ex) { (failures ??= []).Add(ex); }
        }
        _owned.Clear();
        _instances.Clear();
        _tracked.Clear();
        if (failures is not null) throw new AggregateException(failures);
    }
}
