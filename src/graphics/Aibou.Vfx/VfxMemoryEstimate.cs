using Aibou.Rhi;

namespace Aibou.Vfx;

/// <summary>Conservative memory and transfer estimates for one VFX allocation and compute dispatch.</summary>
/// <param name="ResidentBytes">Bytes reserved by the allocation.</param>
/// <param name="BytesReadPerDispatch">Estimated bytes read by one compute dispatch.</param>
/// <param name="BytesWrittenPerDispatch">Estimated bytes written by one compute dispatch.</param>
public readonly record struct VfxMemoryEstimate(
    ulong ResidentBytes,
    ulong BytesReadPerDispatch,
    ulong BytesWrittenPerDispatch)
{
    /// <summary>Estimated read-plus-write bandwidth for one dispatch.</summary>
    public ulong DispatchBandwidthBytes => checked(BytesReadPerDispatch + BytesWrittenPerDispatch);

    /// <summary>Estimates storage and full-record read/write traffic for the fixed 64-byte GPU particle layout.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The particle count is zero.</exception>
    public static VfxMemoryEstimate ForParticles(uint count)
    {
        ArgumentOutOfRangeException.ThrowIfZero(count);
        ulong bytes = checked((ulong)count * 64);
        return new VfxMemoryEstimate(bytes, bytes, bytes);
    }

    /// <summary>Two resident float4 buffers, one output and the specified number of input samples per cell.</summary>
    public static VfxMemoryEstimate ForGrid(int width, int height, int depth, int readsPerCell = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        ArgumentOutOfRangeException.ThrowIfNegative(readsPerCell);
        checked
        {
            ulong bytes = (ulong)width * (ulong)height * (ulong)depth * 16;
            return new VfxMemoryEstimate(bytes * 2, bytes * (ulong)readsPerCell, bytes);
        }
    }

    /// <summary>Selects host-visible placement only for unified-memory devices and buffers not requiring GPU writes.</summary>
    public static RhiHeapType SelectBufferHeapType(RhiDeviceCapabilities capabilities, RhiBufferUsage usage)
    {
        if (usage == RhiBufferUsage.None)
        {
            throw new ArgumentOutOfRangeException(nameof(usage));
        }

        const RhiBufferUsage gpuWritableOnlyOnDefault =
            RhiBufferUsage.UnorderedAccess | RhiBufferUsage.AccelerationStructure | RhiBufferUsage.CopyDst;
        return capabilities.MemoryTopology == RhiMemoryTopology.Unified
            && (usage & gpuWritableOnlyOnDefault) == 0
                ? RhiHeapType.Upload
                : RhiHeapType.Default;
    }
}
