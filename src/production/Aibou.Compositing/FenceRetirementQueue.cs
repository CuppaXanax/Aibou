namespace Aibou.Compositing;

/// <summary>Retires GPU-referenced managed resources only after their submission fence has completed.</summary>
public sealed class FenceRetirementQueue : IDisposable
{
    private readonly Entry[] _entries;
    private readonly Action _waitForGpuIdle;
    private int _count;
    private bool _disposed;

    /// <summary>Creates a bounded retirement queue.</summary>
    public FenceRetirementQueue(int capacity, Action waitForGpuIdle)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentNullException.ThrowIfNull(waitForGpuIdle);
        _entries = new Entry[capacity];
        _waitForGpuIdle = waitForGpuIdle;
    }

    /// <summary>Number of resources awaiting completed fences.</summary>
    public int PendingCount => _count;

    /// <summary>Schedules a resource for disposal after the specified fence value completes.</summary>
    public void Retire(IDisposable resource, ulong fenceValue)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(resource);
        for (int i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_entries[i].Resource, resource))
            {
                throw new InvalidOperationException("A resource may only be retired once.");
            }
        }

        if (_count == _entries.Length)
        {
            throw new InvalidOperationException("The bounded GPU retirement queue is full.");
        }

        _entries[_count++] = new Entry(resource, fenceValue);
    }

    /// <summary>Disposes all resources whose fence value is no greater than the completed value.</summary>
    public int Collect(ulong completedFenceValue)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int released = 0;
        int write = 0;
        for (int i = 0; i < _count; i++)
        {
            Entry entry = _entries[i];
            if (entry.FenceValue <= completedFenceValue)
            {
                entry.Resource.Dispose();
                released++;
            }
            else
            {
                _entries[write++] = entry;
            }
        }

        Array.Clear(_entries, write, _count - write);
        _count = write;
        return released;
    }

    /// <summary>Waits for GPU idle and disposes all remaining resources.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_count > 0)
        {
            _waitForGpuIdle();
            for (int i = 0; i < _count; i++)
            {
                _entries[i].Resource.Dispose();
            }
        }

        Array.Clear(_entries);
        _count = 0;
        _disposed = true;
    }

    private readonly record struct Entry(IDisposable Resource, ulong FenceValue);
}
