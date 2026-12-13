using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Manages per-remote-entity <see cref="SnapshotRing"/> buffers indexed by <see cref="NetEntityId"/> and evaluates smooth <see cref="Vector3.Lerp(Vector3, Vector3, float)"/> and <see cref="Quaternion.Slerp"/> poses at <c>renderTime - interpolationDelay</c> with bounded extrapolation and zero steady-state allocations.
/// </summary>
public sealed class InterpolationController
{
    private readonly SnapshotRing[] _rings;
    private readonly byte[] _generations;

    /// <summary>
    /// Initializes a new instance of the <see cref="InterpolationController"/> class.
    /// </summary>
    /// <param name="maxEntities">The maximum number of tracked network entity slots. Defaults to 2048.</param>
    /// <param name="ringCapacity">The per-entity snapshot ring capacity. Defaults to 32.</param>
    /// <param name="interpolationDelayTicks">The playback delay behind the estimated server tick in ticks. Defaults to 2.0.</param>
    /// <param name="maxExtrapolationTicks">The maximum bounded extrapolation window in ticks when packets arrive late. Defaults to 15.0 (~250 ms at 60 Hz).</param>
    public InterpolationController(
        int maxEntities = 2048,
        int ringCapacity = 32,
        double interpolationDelayTicks = 2.0,
        double maxExtrapolationTicks = 15.0)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxEntities);
        ArgumentOutOfRangeException.ThrowIfLessThan(ringCapacity, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(interpolationDelayTicks);
        ArgumentOutOfRangeException.ThrowIfNegative(maxExtrapolationTicks);

        MaxEntities = maxEntities;
        RingCapacity = ringCapacity;
        InterpolationDelayTicks = interpolationDelayTicks;
        MaxExtrapolationTicks = maxExtrapolationTicks;

        _rings = new SnapshotRing[maxEntities];
        _generations = new byte[maxEntities];
        for (int i = 0; i < maxEntities; i++)
        {
            _rings[i] = new SnapshotRing(ringCapacity);
        }
    }

    /// <summary>
    /// Gets the maximum number of network entities supported by this controller.
    /// </summary>
    public int MaxEntities { get; }

    /// <summary>
    /// Gets the per-entity snapshot history capacity.
    /// </summary>
    public int RingCapacity { get; }

    /// <summary>
    /// Gets or sets the interpolation delay in ticks subtracted from the estimated server tick during sampling.
    /// </summary>
    public double InterpolationDelayTicks { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of ticks allowed for bounded extrapolation when snapshots arrive late.
    /// </summary>
    public double MaxExtrapolationTicks { get; set; }

    /// <summary>
    /// Records an authoritative pose snapshot for remote entity <paramref name="netId"/> at <paramref name="tick"/>.
    /// </summary>
    public void RecordSnapshot(NetEntityId netId, NetTick tick, Vector3 position, Quaternion rotation)
    {
        if (!netId.IsValid || (uint)netId.Index >= (uint)MaxEntities)
        {
            return;
        }

        int idx = netId.Index;
        if (_generations[idx] != netId.Generation)
        {
            _rings[idx].Clear();
            _generations[idx] = netId.Generation;
        }

        _rings[idx].Push(tick, position, rotation);
    }

    /// <summary>
    /// Evaluates the interpolated (or boundedly extrapolated) pose for <paramref name="netId"/> at <c>currentServerTickEstimate - InterpolationDelayTicks</c>.
    /// </summary>
    public bool TrySample(NetEntityId netId, double currentServerTickEstimate, out Vector3 position, out Quaternion rotation)
    {
        if (!netId.IsValid || (uint)netId.Index >= (uint)MaxEntities || _generations[netId.Index] != netId.Generation)
        {
            position = Vector3.Zero;
            rotation = Quaternion.Identity;
            return false;
        }

        double renderTick = currentServerTickEstimate - InterpolationDelayTicks;
        return _rings[netId.Index].TryEvaluate(renderTick, MaxExtrapolationTicks, out position, out rotation);
    }

    /// <summary>
    /// Clears snapshot history for <paramref name="netId"/> when the entity leaves scope or is destroyed.
    /// </summary>
    public void RemoveEntity(NetEntityId netId)
    {
        if (!netId.IsValid || (uint)netId.Index >= (uint)MaxEntities)
        {
            return;
        }

        int idx = netId.Index;
        if (_generations[idx] == netId.Generation)
        {
            _rings[idx].Clear();
            _generations[idx] = 0;
        }
    }

    /// <summary>
    /// Clears all tracked entity snapshot rings.
    /// </summary>
    public void Clear()
    {
        for (int i = 0; i < _rings.Length; i++)
        {
            _rings[i].Clear();
            _generations[i] = 0;
        }
    }
}
