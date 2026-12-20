using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Core.Diagnostics;

namespace Aibou.Core.Memory;

/// <summary>
/// Statically provisioned unmanaged bump allocator reset at frame boundaries.
/// Guarantees zero GC allocations for transient per-frame engine data.
/// </summary>
[MustDispose]
[SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "LinearArena reports native allocation and hard-budget exhaustion as OutOfMemoryException.")]
public sealed unsafe class LinearArena : IDisposable
{
    private byte* _basePtr;
    private readonly nuint _capacity;
    private nuint _offset;
    private nuint _highWaterMark;
    private readonly MemoryBudgetTracker? _tracker;
    private readonly MemoryDomain _domain;
    private int _disposed;

    /// <summary>Initializes a new instance of <see cref="LinearArena"/>.</summary>
    public LinearArena(nuint capacityBytes, nuint alignment = 64, MemoryBudgetTracker? tracker = null, MemoryDomain domain = MemoryDomain.UnmanagedArena)
    {
        ArgumentOutOfRangeException.ThrowIfZero(capacityBytes);
        _capacity = capacityBytes;
        _tracker = tracker;
        _domain = domain;
        if (_tracker is not null && !_tracker.TryReserveHard(domain, checked((long)capacityBytes)))
        {
            throw new OutOfMemoryException($"LinearArena allocation exceeds the {domain} hard memory budget.");
        }

        try
        {
            _basePtr = (byte*)NativeMemory.AlignedAlloc(capacityBytes, alignment);
            if (_basePtr is null)
            {
                throw new OutOfMemoryException("Native memory allocation for LinearArena failed.");
            }
        }
        catch
        {
            _tracker?.RecordRelease(domain, checked((long)capacityBytes));
            throw;
        }

        _offset = 0;
        _highWaterMark = 0;
    }

    /// <summary>Gets the capacity bytes.</summary>
    public nuint CapacityBytes => _capacity;
    /// <summary>Gets the used bytes.</summary>
    public nuint UsedBytes => _offset;
    /// <summary>Gets the high water mark bytes.</summary>
    public nuint HighWaterMarkBytes => _highWaterMark;

    /// <summary>Reserves an aligned byte range from the arena; throws <see cref="OutOfMemoryException"/> when capacity is exhausted.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "LinearArena intentionally signals native arena exhaustion with OutOfMemoryException.")]
    public void* AllocateRaw(nuint byteCount, nuint alignment = 16)
    {
        if (!nuint.IsPow2(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment));
        }
        nuint alignedOffset = checked(_offset + (alignment - 1)) & ~(alignment - 1);
        if (alignedOffset > _capacity || byteCount > _capacity - alignedOffset)
        {
            throw new OutOfMemoryException($"LinearArena exhausted: requested {byteCount} bytes (used {_offset}/{_capacity}).");
        }

        nuint nextOffset = alignedOffset + byteCount;
        _offset = nextOffset;
        if (nextOffset > _highWaterMark)
        {
            _highWaterMark = nextOffset;
        }

        return _basePtr + alignedOffset;
    }

    /// <summary>Reserves storage from the preallocated arena and returns it as a typed span.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<T> Allocate<T>(int count, bool zeroInit = false) where T : unmanaged
    {
        if (count <= 0)
        {
            return Span<T>.Empty;
        }

        nuint byteCount = checked((nuint)count * (nuint)sizeof(T));
        nuint alignment = (nuint)System.Math.Max(16, Unsafe.SizeOf<T>() >= 16 ? 16 : 8);
        void* ptr = AllocateRaw(byteCount, alignment);
        if (zeroInit)
        {
            NativeMemory.Clear(ptr, byteCount);
        }
        return new Span<T>(ptr, count);
    }

    /// <summary>Reserves aligned arena storage for one unmanaged value and returns it by reference.</summary>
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

    /// <summary>Resets the current state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [ThreadAffine]
    public void Reset()
    {
        _offset = 0;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_basePtr != null)
        {
            NativeMemory.AlignedFree(_basePtr);
            _basePtr = null;
            _tracker?.RecordRelease(_domain, (long)_capacity);
        }
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the arena if it has not already been disposed.</summary>
    ~LinearArena() => Dispose();
}
