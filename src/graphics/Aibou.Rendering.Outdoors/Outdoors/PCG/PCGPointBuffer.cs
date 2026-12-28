using System.Buffers;

namespace Aibou.Rendering.Outdoors.PCG;

/// <summary>Reusable pooled storage for PCG output; dispose it to return its backing array.</summary>
public sealed class PCGPointBuffer : IDisposable
{
    private PCGPoint[] _items;
    private int _count;
    private bool _disposed;

    /// <summary>Rents reusable point storage.</summary>
    /// <param name="capacity">Minimum initial capacity.</param>
    public PCGPointBuffer(int capacity = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _items = ArrayPool<PCGPoint>.Shared.Rent(capacity);
    }

    /// <summary>Number of live points.</summary>
    public int Count
    {
        get => _count;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, _items.Length);
            _count = value;
        }
    }
    /// <summary>Current rented capacity.</summary>
    public int Capacity => _items.Length;
    /// <summary>Live point span.</summary>
    public Span<PCGPoint> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _items.AsSpan(0, _count);
        }
    }

    internal Span<PCGPoint> WritableSpan
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _items;
        }
    }

    internal void EnsureCapacity(int required)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (required <= _items.Length)
        {
            return;
        }

        _items = Grow(_items, _count, required);
    }

    /// <summary>Appends a point and grows pooled storage when necessary.</summary>
    public void Add(PCGPoint point)
    {
        EnsureCapacity(checked(Count + 1));
        _items[_count++] = point;
    }

    internal ref PCGPoint At(int index) => ref _items[index];

    private static PCGPoint[] Grow(PCGPoint[] previous, int count, int capacity)
    {
        PCGPoint[] replacement = ArrayPool<PCGPoint>.Shared.Rent(capacity);
        previous.AsSpan(0, count).CopyTo(replacement);
        ArrayPool<PCGPoint>.Shared.Return(previous, clearArray: true);
        return replacement;
    }

    /// <summary>Clears live points while retaining pooled capacity.</summary>
    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _items.AsSpan(0, _count).Clear();
        _count = 0;
    }

    /// <summary>Returns the backing array to the shared pool.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _count = 0;
        ArrayPool<PCGPoint>.Shared.Return(_items, clearArray: true);
        _items = [];
    }
}
