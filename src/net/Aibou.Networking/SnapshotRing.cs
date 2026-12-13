using System.Numerics;

namespace Aibou.Networking;

/// <summary>
/// Fixed-capacity sorted ring buffer storing per-entity <c>(NetTick, Vector3 Position, Quaternion Rotation)</c> snapshots for smooth remote entity interpolation and bounded extrapolation with zero steady-state allocations.
/// </summary>
public sealed class SnapshotRing
{
    private readonly NetTick[] _ticks;
    private readonly Vector3[] _positions;
    private readonly Quaternion[] _rotations;
    private int _count;

    /// <summary>
    /// Initializes a new instance of the <see cref="SnapshotRing"/> class.
    /// </summary>
    /// <param name="capacity">The maximum number of historical snapshots retained. Defaults to 32.</param>
    public SnapshotRing(int capacity = 32)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        Capacity = capacity;
        _ticks = new NetTick[capacity];
        _positions = new Vector3[capacity];
        _rotations = new Quaternion[capacity];
    }

    /// <summary>
    /// Gets the maximum number of snapshots held by this ring.
    /// </summary>
    public int Capacity { get; }

    /// <summary>
    /// Gets the number of snapshots currently stored in ascending tick order.
    /// </summary>
    public int Count => _count;

    /// <summary>
    /// Gets the newest <see cref="NetTick"/> stored, or default if empty.
    /// </summary>
    public NetTick NewestTick => _count > 0 ? _ticks[_count - 1] : default;

    /// <summary>
    /// Gets the oldest <see cref="NetTick"/> stored, or default if empty.
    /// </summary>
    public NetTick OldestTick => _count > 0 ? _ticks[0] : default;

    /// <summary>
    /// Inserts or updates a snapshot in ascending <see cref="NetTick"/> order, evicting the oldest snapshot when full.
    /// </summary>
    public void Push(NetTick tick, Vector3 position, Quaternion rotation)
    {
        Quaternion normalized = rotation.LengthSquared() > 1e-6f ? Quaternion.Normalize(rotation) : Quaternion.Identity;

        if (_count == 0)
        {
            _ticks[0] = tick;
            _positions[0] = position;
            _rotations[0] = normalized;
            _count = 1;
            return;
        }

        // Fast path: strictly newer than newest.
        int newestDiff = tick.Difference(_ticks[_count - 1]);
        if (newestDiff > 0)
        {
            if (_count == Capacity)
            {
                Array.Copy(_ticks, 1, _ticks, 0, Capacity - 1);
                Array.Copy(_positions, 1, _positions, 0, Capacity - 1);
                Array.Copy(_rotations, 1, _rotations, 0, Capacity - 1);
                _count = Capacity - 1;
            }

            _ticks[_count] = tick;
            _positions[_count] = position;
            _rotations[_count] = normalized;
            _count++;
            return;
        }

        if (newestDiff == 0)
        {
            _positions[_count - 1] = position;
            _rotations[_count - 1] = normalized;
            return;
        }

        // Out-of-order insertion: find insertion index.
        int insertAt = _count;
        for (int i = _count - 1; i >= 0; i--)
        {
            int diff = tick.Difference(_ticks[i]);
            if (diff == 0)
            {
                _positions[i] = position;
                _rotations[i] = normalized;
                return;
            }

            if (diff > 0)
            {
                insertAt = i + 1;
                break;
            }

            insertAt = i;
        }

        if (_count == Capacity)
        {
            if (insertAt == 0)
            {
                // Older than all retained snapshots.
                return;
            }

            // Shift [1..insertAt-1] left by 1 to make room at insertAt - 1.
            for (int i = 0; i < insertAt - 1; i++)
            {
                _ticks[i] = _ticks[i + 1];
                _positions[i] = _positions[i + 1];
                _rotations[i] = _rotations[i + 1];
            }

            _ticks[insertAt - 1] = tick;
            _positions[insertAt - 1] = position;
            _rotations[insertAt - 1] = normalized;
        }
        else
        {
            for (int i = _count; i > insertAt; i--)
            {
                _ticks[i] = _ticks[i - 1];
                _positions[i] = _positions[i - 1];
                _rotations[i] = _rotations[i - 1];
            }

            _ticks[insertAt] = tick;
            _positions[insertAt] = position;
            _rotations[insertAt] = normalized;
            _count++;
        }
    }

    /// <summary>
    /// Evaluates the smoothly interpolated (or boundedly extrapolated) pose at <paramref name="renderTick"/>.
    /// </summary>
    /// <param name="renderTick">The fractional target render tick (typically <c>estimatedServerTick - interpolationDelayTicks</c>).</param>
    /// <param name="maxExtrapolationTicks">The maximum number of ticks allowed for linear extrapolation beyond <see cref="NewestTick"/>.</param>
    /// <param name="position">Receives the evaluated world-space position.</param>
    /// <param name="rotation">Receives the evaluated world-space orientation.</param>
    /// <returns><see langword="true"/> if at least one snapshot was available; otherwise, <see langword="false"/>.</returns>
    public bool TryEvaluate(double renderTick, double maxExtrapolationTicks, out Vector3 position, out Quaternion rotation)
    {
        if (_count == 0)
        {
            position = Vector3.Zero;
            rotation = Quaternion.Identity;
            return false;
        }

        if (_count == 1)
        {
            position = _positions[0];
            rotation = _rotations[0];
            return true;
        }

        double oldest = _ticks[0].Value;
        double newest = _ticks[_count - 1].Value;

        if (renderTick <= oldest)
        {
            position = _positions[0];
            rotation = _rotations[0];
            return true;
        }

        if (renderTick >= newest)
        {
            double extra = renderTick - newest;
            double clampedExtra = maxExtrapolationTicks > 0.0
                ? System.Math.Min(extra, maxExtrapolationTicks)
                : 0.0;

            if (clampedExtra <= 1e-6)
            {
                position = _positions[_count - 1];
                rotation = _rotations[_count - 1];
                return true;
            }

            int dt = _ticks[_count - 1].Difference(_ticks[_count - 2]);
            if (dt > 0)
            {
                float ratio = (float)(clampedExtra / dt);
                Vector3 vel = _positions[_count - 1] - _positions[_count - 2];
                position = _positions[_count - 1] + (vel * ratio);
            }
            else
            {
                position = _positions[_count - 1];
            }

            rotation = _rotations[_count - 1];
            return true;
        }

        // Find bracketing pair [i, i + 1] where _ticks[i] <= renderTick <= _ticks[i + 1].
        for (int i = _count - 2; i >= 0; i--)
        {
            double t0 = _ticks[i].Value;
            if (renderTick >= t0)
            {
                double t1 = _ticks[i + 1].Value;
                double span = t1 - t0;
                float alpha = span > 1e-9 ? (float)System.Math.Clamp((renderTick - t0) / span, 0.0, 1.0) : 0f;
                position = Vector3.Lerp(_positions[i], _positions[i + 1], alpha);
                rotation = Quaternion.Slerp(_rotations[i], _rotations[i + 1], alpha);
                return true;
            }
        }

        position = _positions[0];
        rotation = _rotations[0];
        return true;
    }

    /// <summary>
    /// Removes all stored snapshots from this ring.
    /// </summary>
    public void Clear()
    {
        _count = 0;
    }
}
