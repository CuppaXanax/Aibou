namespace Aibou.Media;

/// <summary>Thread-safe bounded FIFO that transfers buffer ownership only when writes succeed.</summary>
public sealed class BoundedMediaQueue : IDisposable
{
    private readonly object _gate = new();
    private readonly Queue<MediaBuffer> _items;
    private readonly int _capacity;
    private readonly long _maximumBytes;
    private long _queuedBytes;
    private bool _disposed;

    /// <summary>Creates a queue with fixed positive item and byte capacities.</summary>
    public BoundedMediaQueue(int capacity, long maximumBytes = 67_108_864)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        _capacity = capacity;
        _maximumBytes = maximumBytes;
        _items = new Queue<MediaBuffer>(capacity);
    }

    /// <summary>Gets the configured maximum number of queued buffers.</summary>
    public int Capacity => _capacity;

    /// <summary>Gets the maximum number of queued payload bytes.</summary>
    public long MaximumBytes => _maximumBytes;

    /// <summary>Gets the current number of queued buffers.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    /// <summary>Gets the sum of complete owned memory regions currently queued.</summary>
    public long QueuedBytes
    {
        get
        {
            lock (_gate)
            {
                return _queuedBytes;
            }
        }
    }

    /// <summary>Attempts to enqueue a buffer. Ownership transfers only when true is returned.</summary>
    public bool TryWrite(MediaBuffer buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_items.Count == _capacity || buffer.OwnedBytes > _maximumBytes - _queuedBytes)
            {
                return false;
            }

            buffer.TransferToQueue();
            _items.Enqueue(buffer);
            _queuedBytes += buffer.OwnedBytes;
            return true;
        }
    }

    /// <summary>Attempts to dequeue the oldest buffer; the caller owns a returned buffer.</summary>
    public bool TryRead(out MediaBuffer? buffer)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_items.TryDequeue(out buffer))
            {
                _queuedBytes -= buffer.OwnedBytes;
                buffer.TransferFromQueue();
                return true;
            }

            buffer = null;
            return false;
        }
    }

    /// <summary>Disposes queued buffers, for example after a seek or generation change.</summary>
    public void Flush()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            while (_items.TryDequeue(out MediaBuffer? buffer))
            {
                _queuedBytes -= buffer.OwnedBytes;
                buffer.DisposeFromQueue();
            }
        }
    }

    /// <summary>Disposes all queued buffers and prevents further access.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            while (_items.TryDequeue(out MediaBuffer? buffer))
            {
                _queuedBytes -= buffer.OwnedBytes;
                buffer.DisposeFromQueue();
            }
        }
    }
}
