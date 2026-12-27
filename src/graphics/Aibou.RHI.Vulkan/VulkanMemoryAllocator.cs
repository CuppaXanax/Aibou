using Aibou.Core.Memory;

namespace Aibou.RHI.Vulkan;

internal sealed class VulkanMemoryAllocator
{
    private readonly IVulkanMemoryBackend _backend;
    private readonly ulong _blockBytes;
    private readonly ulong _atomSize;
    private readonly uint _maxBlocks;
    private readonly MemoryBudgetTracker? _budgets;
    private readonly List<Block> _blocks = [];

    internal VulkanMemoryAllocator(IVulkanMemoryBackend backend, ulong blockBytes, ulong atomSize, uint maxBlocks,
        MemoryBudgetTracker? budgets = null)
    {
        ArgumentOutOfRangeException.ThrowIfZero(blockBytes);
        ArgumentOutOfRangeException.ThrowIfZero(maxBlocks);
        if (!ulong.IsPow2(atomSize))
        {
            throw new ArgumentOutOfRangeException(nameof(atomSize));
        }

        _backend = backend;
        _blockBytes = blockBytes;
        _atomSize = atomSize;
        _maxBlocks = maxBlocks;
        _budgets = budgets;
    }

    internal Allocation Allocate(ulong size, ulong alignment, uint type, VulkanMemoryKind kind, ulong dedicatedResource = 0)
    {
        ArgumentOutOfRangeException.ThrowIfZero(size);
        if (!ulong.IsPow2(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment));
        }

        // A mapped slice owns whole non-coherent atoms. A standalone allocation may
        // end on a partial atom because its range extends to the end of the memory.
        ulong atom = kind == VulkanMemoryKind.MappedBuffer ? _atomSize : 1;
        ulong padding = Padding(size, atom);
        bool shared = dedicatedResource == 0 && size <= _blockBytes && padding <= _blockBytes - size;
        if (shared)
        {
            size += padding;
            alignment = Math.Max(alignment, atom);
            foreach (Block candidate in _blocks)
            {
                if (candidate.Type != type || candidate.Kind != kind)
                {
                    continue;
                }
                if (candidate.TryReserve(size, alignment) is ulong offset)
                {
                    return new Allocation(candidate, offset, size);
                }
            }
        }

        if (_blocks.Count >= _maxBlocks)
        {
            throw new InvalidOperationException($"Vulkan memory block limit ({_maxBlocks}) reached.");
        }

        ulong capacity = shared ? _blockBytes : size;
        _blocks.EnsureCapacity(_blocks.Count + 1);
        MemoryDomain domain = kind == VulkanMemoryKind.MappedBuffer
            ? MemoryDomain.GpuUpload
            : MemoryDomain.GpuResident;
        bool reserved = TryReserveBacking(domain, capacity);
        if (!reserved && capacity > size)
        {
            capacity = size;
            shared = false;
            reserved = TryReserveBacking(domain, capacity);
        }

        if (!reserved)
        {
            throw new InvalidOperationException(
                $"Vulkan memory domain '{domain}' hard limit cannot reserve a {capacity}-byte device-memory block.");
        }

        Block block = new(this, type, kind, capacity, size, domain);
        try
        {
            (block.Memory, block.Mapped) = _backend.Allocate(capacity, type, kind, dedicatedResource);
        }
        catch (InsufficientMemoryException) when (capacity > size)
        {
            // Never require a whole arena's worth of free heap for one small resource.
            _budgets?.RecordRelease(domain, checked((long)capacity));
            if (!TryReserveBacking(domain, size))
            {
                throw new InvalidOperationException(
                    $"Vulkan memory domain '{domain}' hard limit cannot reserve a {size}-byte device-memory block.");
            }

            block = new(this, type, kind, size, size, domain);
            try
            {
                (block.Memory, block.Mapped) = _backend.Allocate(size, type, kind, dedicatedResource);
            }
            catch
            {
                _budgets?.RecordRelease(domain, checked((long)size));
                throw;
            }
        }
        catch
        {
            _budgets?.RecordRelease(domain, checked((long)capacity));
            throw;
        }

        try
        {
            _blocks.Add(block);
        }
        catch
        {
            _backend.Free(block.Memory, block.Mapped);
            _budgets?.RecordRelease(domain, checked((long)block.Capacity));
            throw;
        }
        return new Allocation(block, 0, size);
    }

    private bool TryReserveBacking(MemoryDomain domain, ulong capacity)
    {
        return _budgets is null || _budgets.TryReserveHard(domain, checked((long)capacity));
    }

    private static ulong Padding(ulong value, ulong alignment) => unchecked(0UL - value) & (alignment - 1);

    internal sealed class Allocation(Block block, ulong offset, ulong size) : IDisposable
    {
        private bool _released;
        internal ulong Memory => block.Memory;
        internal nint Mapped => block.Mapped == 0 ? 0 : block.Mapped + (nint)Offset;
        internal ulong Offset { get; } = offset;
        internal ulong Size { get; } = size;

        public void Dispose()
        {
            if (!_released)
            {
                _released = true;
                block.Release(Offset, Size);
            }
        }
    }

    internal sealed class Block(VulkanMemoryAllocator owner, uint type, VulkanMemoryKind kind, ulong capacity, ulong firstSize, MemoryDomain domain)
    {
        private readonly List<(ulong Start, ulong End)> _free = firstSize == capacity ? [] : [(firstSize, capacity)];
        private int _live = 1;
        internal uint Type { get; } = type;
        internal VulkanMemoryKind Kind { get; } = kind;
        internal ulong Capacity { get; } = capacity;
        internal ulong Memory { get; set; }
        internal nint Mapped { get; set; }

        internal ulong? TryReserve(ulong size, ulong alignment)
        {
            for (int i = 0; i < _free.Count; i++)
            {
                var (start, end) = _free[i];
                ulong padding = Padding(start, alignment);
                if (padding > end - start || size > end - start - padding)
                {
                    continue;
                }

                ulong offset = start + padding;
                // Keep room for all future releases so cleanup cannot require list growth.
                _free.EnsureCapacity(_live + 2);
                _free.RemoveAt(i);
                if (offset > start)
                {
                    _free.Insert(i++, (start, offset));
                }

                if (offset + size < end)
                {
                    _free.Insert(i, (offset + size, end));
                }

                _live++;
                return offset;
            }

            return null;
        }

        internal void Release(ulong offset, ulong size)
        {
            if (--_live == 0)
            {
                owner._blocks.Remove(this);
                owner._backend.Free(Memory, Mapped);
                owner._budgets?.RecordRelease(domain, checked((long)Capacity));
                return;
            }

            int i = 0;
            while (i < _free.Count && _free[i].Start < offset)
            {
                i++;
            }

            ulong end = offset + size;
            if (i < _free.Count && _free[i].Start == end)
            {
                end = _free[i].End;
                _free.RemoveAt(i);
            }

            if (i > 0 && _free[i - 1].End == offset)
            {
                _free[i - 1] = (_free[i - 1].Start, end);
            }
            else
            {
                _free.Insert(i, (offset, end));
            }
        }
    }
}
