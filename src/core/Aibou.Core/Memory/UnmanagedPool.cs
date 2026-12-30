using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Memory;

/// <summary>
/// Fixed-capacity unmanaged generational pool for zero-GC persistent engine resources.
/// </summary>
[MustDispose]
[SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "UnmanagedPool reports native allocation and hard-budget exhaustion as OutOfMemoryException.")]
public sealed unsafe class UnmanagedPool<T> : IDisposable where T : unmanaged
{
    private T* _items;
    private byte* _generations;
    private uint* _freeList;
    private ulong* _activeBits;
    private readonly int _capacity;
    private int _freeCount;
    private int _activeCount;
    private readonly MemoryBudgetTracker? _tracker;
    private readonly long _allocatedBytes;
    private bool _trackerReserved;
    private int _disposed;

    /// <summary>Initializes a new instance of <see cref="UnmanagedPool{T}"/>.</summary>
    public UnmanagedPool(int capacity, MemoryBudgetTracker? tracker = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
        nuint itemsBytes = checked((nuint)capacity * (nuint)sizeof(T));
        nuint genBytes = (nuint)capacity;
        nuint freeBytes = checked((nuint)capacity * (nuint)sizeof(uint));
        nuint activeBytes = checked((nuint)((capacity + 63) >> 6) * (nuint)sizeof(ulong));
        _allocatedBytes = checked((long)(itemsBytes + genBytes + freeBytes + activeBytes));

        _tracker = tracker;
        if (tracker is not null && !tracker.TryReserveHard(MemoryDomain.UnmanagedPool, _allocatedBytes))
        {
            throw new OutOfMemoryException($"UnmanagedPool<{typeof(T).Name}> allocation exceeds the UnmanagedPool hard memory budget.");
        }

        _trackerReserved = tracker is not null;
        try
        {
            _items = (T*)NativeMemory.AlignedAlloc(itemsBytes, 64);
            _generations = (byte*)NativeMemory.AlignedAlloc(genBytes, 16);
            _freeList = (uint*)NativeMemory.AlignedAlloc(freeBytes, 16);
            _activeBits = (ulong*)NativeMemory.AlignedAlloc(activeBytes, 16);
            if (_items is null || _generations is null || _freeList is null || _activeBits is null)
            {
                throw new OutOfMemoryException("Native memory allocation for UnmanagedPool failed.");
            }

            NativeMemory.Clear(_items, itemsBytes);
            NativeMemory.Clear(_activeBits, activeBytes);
            for (int i = 0; i < capacity; i++)
            {
                _generations[i] = 1;
                _freeList[i] = (uint)(capacity - 1 - i);
            }

            _freeCount = capacity;
            _activeCount = 0;
        }
        catch
        {
            if (_items is not null)
            {
                NativeMemory.AlignedFree(_items);
            }
            if (_generations is not null)
            {
                NativeMemory.AlignedFree(_generations);
            }
            if (_freeList is not null)
            {
                NativeMemory.AlignedFree(_freeList);
            }
            if (_activeBits is not null)
            {
                NativeMemory.AlignedFree(_activeBits);
            }

            _items = null;
            _generations = null;
            _freeList = null;
            _activeBits = null;
            tracker?.RecordRelease(MemoryDomain.UnmanagedPool, _allocatedBytes);
            _trackerReserved = false;
            throw;
        }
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
        _activeBits[index >> 6] |= 1UL << (int)(index & 63);
        _items[index] = initialValue;
        _activeCount++;
        return new Handle<T>(index, gen);
    }

    /// <summary>Determines whether this instance is valid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsValid(Handle<T> handle)
    {
        if (!handle.IsValid || _activeBits is null)
        {
            return false;
        }

        uint index = handle.Index;
        return index < (uint)_capacity
            && (_activeBits[index >> 6] & (1UL << (int)(index & 63))) != 0
            && _generations[index] == handle.Generation;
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
        _activeBits[index >> 6] &= ~(1UL << (int)(index & 63));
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
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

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
        if (_activeBits != null)
        {
            NativeMemory.AlignedFree(_activeBits);
            _activeBits = null;
        }
        if (_trackerReserved)
        {
            _tracker!.RecordRelease(MemoryDomain.UnmanagedPool, _allocatedBytes);
            _trackerReserved = false;
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the unmanaged pool when it is disposed.</summary>
    ~UnmanagedPool() => Dispose();
}
