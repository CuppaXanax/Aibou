namespace Aibou.Rhi.Vulkan;

// Keeping optimal images apart from buffers avoids bufferImageGranularity constraints.
internal enum VulkanMemoryKind { Buffer, MappedBuffer, Image }

internal interface IVulkanMemoryBackend
{
    (ulong Memory, nint Mapped) Allocate(ulong size, uint type, VulkanMemoryKind kind, ulong dedicatedResource);
    void Free(ulong memory, nint mapped);
}

internal sealed class VulkanMemoryAllocator
{
    private readonly IVulkanMemoryBackend _backend;
    private readonly ulong _blockBytes;
    private readonly ulong _atomSize;
    private readonly uint _maxBlocks;
    private readonly List<Block> _blocks = [];

    internal VulkanMemoryAllocator(IVulkanMemoryBackend backend, ulong blockBytes, ulong atomSize, uint maxBlocks)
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
                if (candidate.Type == type && candidate.Kind == kind &&
                    candidate.TryReserve(size, alignment) is { } slice)
                {
                    return slice;
                }
            }
        }

        if (_blocks.Count >= _maxBlocks)
        {
            throw new InvalidOperationException($"Vulkan memory block limit ({_maxBlocks}) reached.");
        }

        ulong capacity = shared ? _blockBytes : size;
        _blocks.EnsureCapacity(_blocks.Count + 1);
        Block block = new(this, type, kind, capacity);
        Allocation allocation = block.TryReserve(size, alignment)!;
        try
        {
            (block.Memory, block.Mapped) = _backend.Allocate(capacity, type, kind, dedicatedResource);
        }
        catch (OutOfMemoryException) when (capacity > size)
        {
            // Never require a whole arena's worth of free heap for one small resource.
            block = new(this, type, kind, size);
            allocation = block.TryReserve(size, alignment)!;
            (block.Memory, block.Mapped) = _backend.Allocate(size, type, kind, dedicatedResource);
        }
        _blocks.Add(block);
        return allocation;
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

    internal sealed class Block(VulkanMemoryAllocator owner, uint type, VulkanMemoryKind kind, ulong capacity)
    {
        private readonly List<(ulong Start, ulong End)> _free = [(0, capacity)];
        private int _live;
        internal uint Type { get; } = type;
        internal VulkanMemoryKind Kind { get; } = kind;
        internal ulong Memory { get; set; }
        internal nint Mapped { get; set; }

        internal Allocation? TryReserve(ulong size, ulong alignment)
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
                Allocation allocation = new(this, offset, size);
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
                return allocation;
            }

            return null;
        }

        internal void Release(ulong offset, ulong size)
        {
            if (--_live == 0)
            {
                owner._blocks.Remove(this);
                owner._backend.Free(Memory, Mapped);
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
