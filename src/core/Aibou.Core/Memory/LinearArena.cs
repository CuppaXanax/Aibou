using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Core.Memory;

/// <summary>
/// Statically provisioned unmanaged bump allocator reset at frame boundaries.
/// Guarantees zero GC allocations for transient per-frame engine data.
/// </summary>
public sealed unsafe class LinearArena : IDisposable
{
    private byte* _basePtr;
    private readonly nuint _capacity;
    private nuint _offset;
    private nuint _highWaterMark;
    private readonly MemoryBudgetTracker? _tracker;
    private readonly MemoryDomain _domain;
    private bool _disposed;

    public LinearArena(nuint capacityBytes, nuint alignment = 64, MemoryBudgetTracker? tracker = null, MemoryDomain domain = MemoryDomain.UnmanagedArena)
    {
        ArgumentOutOfRangeException.ThrowIfZero(capacityBytes);
        _capacity = capacityBytes;
        _basePtr = (byte*)NativeMemory.AlignedAlloc(capacityBytes, alignment);
        _offset = 0;
        _highWaterMark = 0;
        _tracker = tracker;
        _domain = domain;
        _tracker?.RecordAllocation(_domain, (long)capacityBytes);
    }

    public nuint CapacityBytes => _capacity;
    public nuint UsedBytes => _offset;
    public nuint HighWaterMarkBytes => _highWaterMark;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void* AllocateRaw(nuint byteCount, nuint alignment = 16)
    {
        nuint alignedOffset = (_offset + (alignment - 1)) & ~(alignment - 1);
        nuint nextOffset = alignedOffset + byteCount;
        if (nextOffset > _capacity)
        {
            throw new OutOfMemoryException($"LinearArena exhausted: requested {byteCount} bytes (used {_offset}/{_capacity}).");
        }

        _offset = nextOffset;
        if (nextOffset > _highWaterMark)
        {
            _highWaterMark = nextOffset;
        }

        return _basePtr + alignedOffset;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<T> Allocate<T>(int count, bool zeroInit = false) where T : unmanaged
    {
        if (count <= 0) return Span<T>.Empty;
        nuint byteCount = (nuint)(count * sizeof(T));
        nuint alignment = (nuint)System.Math.Max(16, Unsafe.SizeOf<T>() >= 16 ? 16 : 8);
        void* ptr = AllocateRaw(byteCount, alignment);
        if (zeroInit)
        {
            NativeMemory.Clear(ptr, byteCount);
        }
        return new Span<T>(ptr, count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T AllocateOne<T>(bool zeroInit = false) where T : unmanaged
    {
        void* ptr = AllocateRaw((nuint)sizeof(T), 16);
        if (zeroInit)
        {
            NativeMemory.Clear(ptr, (nuint)sizeof(T));
        }
        return ref Unsafe.AsRef<T>(ptr);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Reset()
    {
        _offset = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_basePtr != null)
        {
            NativeMemory.AlignedFree(_basePtr);
            _basePtr = null;
            _tracker?.RecordRelease(_domain, (long)_capacity);
        }
        GC.SuppressFinalize(this);
    }

    ~LinearArena() => Dispose();
}
