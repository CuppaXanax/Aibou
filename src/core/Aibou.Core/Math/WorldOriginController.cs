using System.Numerics;

namespace Aibou.Core.Math;

/// <summary>
/// Manages floating-origin recentering so single-precision simulation, physics, rendering, and networking subsystems retain sub-millimeter precision across large worlds with zero steady-state allocations.
/// </summary>
public sealed class WorldOriginController
{
    private readonly List<IWorldOriginShiftListener> _listeners = [];
    private float _shiftThreshold;

    /// <summary>Gets the current double-precision global world origin.</summary>
    public WorldOrigin CurrentOrigin { get; private set; }

    /// <summary>
    /// Gets or sets the distance from the local origin (in meters) at which <see cref="TryRecenter"/> triggers an origin shift. Defaults to <c>2048</c> meters.
    /// </summary>
    public float ShiftThreshold
    {
        get => _shiftThreshold;
        set
        {
            if (value <= 0f || !float.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "ShiftThreshold must be finite and positive.");
            }
            _shiftThreshold = value;
        }
    }

    /// <summary>Gets the total number of origin shifts performed by this controller.</summary>
    public long ShiftCount { get; private set; }

    /// <summary>Initializes a new instance of <see cref="WorldOriginController"/>.</summary>
    /// <param name="shiftThreshold">The radial recentering threshold in meters. Defaults to <c>2048</c>.</param>
    /// <param name="initialOrigin">The initial global world origin.</param>
    public WorldOriginController(float shiftThreshold = 2048f, WorldOrigin initialOrigin = default)
    {
        ShiftThreshold = shiftThreshold;
        CurrentOrigin = initialOrigin;
    }

    /// <summary>Registers a listener to be notified whenever the floating origin shifts.</summary>
    public void RegisterListener(IWorldOriginShiftListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        if (!_listeners.Contains(listener))
        {
            _listeners.Add(listener);
        }
    }

    /// <summary>Unregisters a previously registered origin-shift listener.</summary>
    public bool UnregisterListener(IWorldOriginShiftListener listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        return _listeners.Remove(listener);
    }

    /// <summary>
    /// Evaluates whether <paramref name="focalLocalPosition"/> exceeds <see cref="ShiftThreshold"/> and, if so, advances <see cref="CurrentOrigin"/> and notifies all registered listeners with <c>-focalLocalPosition</c> without allocating.
    /// </summary>
    /// <param name="focalLocalPosition">The focal point (such as the player or camera) in current local-space coordinates.</param>
    /// <param name="appliedLocalDelta">Receives the local shift delta applied to world coordinates (<c>-focalLocalPosition</c>) when a shift occurs, or <see cref="Vector3.Zero"/> otherwise.</param>
    /// <returns><c>true</c> if an origin shift occurred; otherwise <c>false</c>.</returns>
    public bool TryRecenter(Vector3 focalLocalPosition, out Vector3 appliedLocalDelta)
    {
        float thresholdSq = _shiftThreshold * _shiftThreshold;
        if (focalLocalPosition.LengthSquared() < thresholdSq)
        {
            appliedLocalDelta = Vector3.Zero;
            return false;
        }

        WorldOrigin newOrigin = CurrentOrigin.Shift(focalLocalPosition);
        CurrentOrigin = newOrigin;
        ShiftCount++;

        Vector3 localShiftDelta = -focalLocalPosition;
        appliedLocalDelta = localShiftDelta;

        for (int i = 0; i < _listeners.Count; i++)
        {
            _listeners[i].OnOriginShifted(localShiftDelta, in newOrigin);
        }

        return true;
    }
}
