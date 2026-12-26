namespace Aibou.Vfx;

/// <summary>Enforces VFX resident-memory and estimated per-frame dispatch-bandwidth limits.</summary>
/// <remarks>Accounting is CPU-only; advancing the supplied RHI frame index resets bandwidth usage without waiting for GPU work.</remarks>
public sealed class VfxMemoryBudget
{
    private readonly object _sync = new();
    private ulong _residentBytes;
    private ulong _frameBandwidthBytes;
    private ulong _frameIndex;
    private bool _hasFrame;

    /// <summary>Creates a budget with explicit resident-memory and per-frame estimated bandwidth limits.</summary>
    public VfxMemoryBudget(ulong maxResidentBytes, ulong maxBandwidthBytesPerFrame)
    {
        MaxResidentBytes = maxResidentBytes;
        MaxBandwidthBytesPerFrame = maxBandwidthBytesPerFrame;
    }

    /// <summary>Maximum bytes retained by VFX allocations admitted through this budget.</summary>
    public ulong MaxResidentBytes { get; }

    /// <summary>Maximum estimated read-plus-write bytes admitted for dispatches in one frame.</summary>
    public ulong MaxBandwidthBytesPerFrame { get; }

    /// <summary>Gets currently reserved VFX allocation bytes.</summary>
    public ulong ResidentBytesInUse
    {
        get
        {
            lock (_sync)
            {
                return _residentBytes;
            }
        }
    }

    /// <summary>Gets estimated dispatch bytes already admitted for the current frame.</summary>
    public ulong BandwidthBytesThisFrame
    {
        get
        {
            lock (_sync)
            {
                return _frameBandwidthBytes;
            }
        }
    }

    /// <summary>Reserves the estimated allocation bytes, throwing when the resident-memory budget would be exceeded.</summary>
    public VfxMemoryBudgetReservation Reserve(in VfxMemoryEstimate estimate)
    {
        lock (_sync)
        {
            if (estimate.ResidentBytes > MaxResidentBytes - _residentBytes)
            {
                throw new InvalidOperationException(
                    $"VFX resident-memory budget exceeded: {estimate.ResidentBytes} requested with {_residentBytes}/{MaxResidentBytes} bytes in use.");
            }

            _residentBytes += estimate.ResidentBytes;
        }

        return new VfxMemoryBudgetReservation(this, estimate.ResidentBytes);
    }

    /// <summary>Admits estimated read-plus-write bandwidth for one dispatch in the supplied RHI frame.</summary>
    /// <exception cref="InvalidOperationException">The frame index moved backwards or the per-frame bandwidth budget would be exceeded.</exception>
    public void RecordDispatch(in VfxMemoryEstimate estimate, ulong frameIndex)
    {
        ulong dispatchBytes = estimate.DispatchBandwidthBytes;
        lock (_sync)
        {
            if (_hasFrame && frameIndex < _frameIndex)
            {
                throw new InvalidOperationException("VFX bandwidth accounting requires non-decreasing RHI frame indices.");
            }

            if (!_hasFrame || frameIndex > _frameIndex)
            {
                _frameIndex = frameIndex;
                _frameBandwidthBytes = 0;
                _hasFrame = true;
            }

            if (dispatchBytes > MaxBandwidthBytesPerFrame - _frameBandwidthBytes)
            {
                throw new InvalidOperationException(
                    $"VFX bandwidth budget exceeded: {dispatchBytes} requested with {_frameBandwidthBytes}/{MaxBandwidthBytesPerFrame} bytes used this frame.");
            }

            _frameBandwidthBytes += dispatchBytes;
        }
    }

    internal void Release(ulong bytes)
    {
        lock (_sync)
        {
            _residentBytes -= bytes;
        }
    }
}
