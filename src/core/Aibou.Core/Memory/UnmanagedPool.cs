using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Memory;

/// <summary>
/// Fixed-capacity unmanaged generational pool for zero-GC persistent engine resources.
/// </summary>
[MustDispose]
public sealed unsafe class UnmanagedPool<T> : IDisposable where T : unmanaged
{
    private T* _items;
    private byte* _generations;
    private uint* _freeList;
    private readonly int _capacity;
    private int _freeCount;
    private int _activeCount;
    private readonly MemoryBudgetTracker? _tracker;
    private readonly long _allocatedBytes;
    private bool _disposed;

    /// <summary>Initializes a new instance of <see cref="UnmanagedPool{T}"/>.</summary>
    public UnmanagedPool(int capacity, MemoryBudgetTracker? tracker = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        nuint itemsBytes = checked((nuint)capacity * (nuint)sizeof(T));
        nuint genBytes = (nuint)capacity;
        nuint freeBytes = checked((nuint)capacity * (nuint)sizeof(uint));
        _allocatedBytes = checked((long)(itemsBytes + genBytes + freeBytes));

        _items = (T*)NativeMemory.AlignedAlloc(itemsBytes, 64);
        _generations = (byte*)NativeMemory.AlignedAlloc(genBytes, 16);
        _freeList = (uint*)NativeMemory.AlignedAlloc(freeBytes, 16);

        NativeMemory.Clear(_items, itemsBytes);
        for (int i = 0; i < capacity; i++)
        {
            _generations[i] = 1; // generation 0 reserved for Invalid handle
            _freeList[i] = (uint)(capacity - 1 - i);
        }

        _freeCount = capacity;
        _activeCount = 0;
        _tracker = tracker;
        _tracker?.RecordAllocation(MemoryDomain.UnmanagedPool, _allocatedBytes);
    }

    /// <summary>Gets the capacity.</summary>
    public int Capacity => _capacity;
    /// <summary>Gets the active count.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>Allocates a pool slot initialized with <paramref name="initialValue"/>; throws <see cref="InvalidOperationException"/> when the fixed capacity is exhausted.</summary>
    public Handle<T> Allocate(in T initialValue = default)
    {
        if (_freeCount == 0)
        {
            throw new InvalidOperationException($"UnmanagedPool<{typeof(T).Name}> capacity ({_capacity}) exhausted.");
        }

        uint index = _freeList[--_freeCount];
        byte gen = _generations[index];
        _items[index] = initialValue;
        _activeCount++;
        return new Handle<T>(index, gen);
    }

    /// <summary>Determines whether this instance is valid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(Handle<T> handle)
    {
        if (!handle.IsValid)
        {
            return false;
        }

        uint index = handle.Index;
        return index < (uint)_capacity && _generations[index] == handle.Generation;
    }

    /// <summary>Returns a mutable reference to the value for a live handle; throws <see cref="InvalidOperationException"/> for stale or invalid handles.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetRef(Handle<T> handle)
    {
        if (!IsValid(handle))
        {
            throw new InvalidOperationException($"Stale or invalid handle: {handle}");
        }
        return ref _items[handle.Index];
    }

    /// <summary>Releases the allocation associated with the supplied handle.</summary>
    public bool Free(Handle<T> handle)
    {
        if (!IsValid(handle))
        {
            return false;
        }

        uint index = handle.Index;
        byte nextGen = (byte)(_generations[index] + 1);
        if (nextGen == 0)
        {
            nextGen = 1;
        }

        _generations[index] = nextGen;
        _items[index] = default;
        _freeList[_freeCount++] = index;
        _activeCount--;
        return true;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_items != null)
        {
            NativeMemory.AlignedFree(_items);
            _items = null;
        }
        if (_generations != null)
        {
            NativeMemory.AlignedFree(_generations);
            _generations = null;
        }
        if (_freeList != null)
        {
            NativeMemory.AlignedFree(_freeList);
            _freeList = null;
        }
        _tracker?.RecordRelease(MemoryDomain.UnmanagedPool, _allocatedBytes);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the unmanaged pool when it is disposed.</summary>
    ~UnmanagedPool() => Dispose();
}
