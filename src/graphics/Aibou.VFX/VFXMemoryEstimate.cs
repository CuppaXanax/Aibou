using Aibou.RHI;

namespace Aibou.VFX;

/// <summary>Conservative memory and transfer estimates for one VFX allocation and compute dispatch.</summary>
/// <param name="ResidentBytes">Bytes reserved by the allocation.</param>
/// <param name="BytesReadPerDispatch">Estimated bytes read by one compute dispatch.</param>
/// <param name="BytesWrittenPerDispatch">Estimated bytes written by one compute dispatch.</param>
public readonly record struct VFXMemoryEstimate(
    ulong ResidentBytes,
    ulong BytesReadPerDispatch,
    ulong BytesWrittenPerDispatch)
{
    /// <summary>Estimated read-plus-write bandwidth for one dispatch.</summary>
    public ulong DispatchBandwidthBytes => checked(BytesReadPerDispatch + BytesWrittenPerDispatch);

    /// <summary>Estimates storage and full-record read/write traffic for the fixed 64-byte GPU particle layout.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The particle count is zero.</exception>
    public static VFXMemoryEstimate ForParticles(uint count)
    {
        ArgumentOutOfRangeException.ThrowIfZero(count);
        ulong bytes = checked((ulong)count * 64);
        return new VFXMemoryEstimate(bytes, bytes, bytes);
    }

    /// <summary>Two resident float4 buffers, one output and the specified number of input samples per cell.</summary>
    public static VFXMemoryEstimate ForGrid(int width, int height, int depth, int readsPerCell = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        ArgumentOutOfRangeException.ThrowIfNegative(readsPerCell);
        checked
        {
            ulong bytes = (ulong)width * (ulong)height * (ulong)depth * 16;
            return new VFXMemoryEstimate(bytes * 2, bytes * (ulong)readsPerCell, bytes);
        }
    }

    /// <summary>Selects host-visible placement only for unified-memory devices and buffers not requiring GPU writes.</summary>
    public static RHIHeapType SelectBufferHeapType(RHIDeviceCapabilities capabilities, RHIBufferUsage usage)
    {
        if (usage == RHIBufferUsage.None)
        {
            throw new ArgumentOutOfRangeException(nameof(usage));
        }

        const RHIBufferUsage gpuWritableOnlyOnDefault =
            RHIBufferUsage.UnorderedAccess | RHIBufferUsage.AccelerationStructure | RHIBufferUsage.CopyDst;
        return capabilities.MemoryTopology == RHIMemoryTopology.Unified
            && (usage & gpuWritableOnlyOnDefault) == 0
                ? RHIHeapType.Upload
                : RHIHeapType.Default;
    }
}
