namespace Aibou.Core.Time;

/// <summary>
/// Provides the single unified simulation clock, frame timing clamp, and fixed-timestep accumulator shared across the runtime and world subsystems.
/// </summary>
public sealed class SimulationClock
{
    private readonly List<FixedStepCallbackEntry> _callbacks = [];
    private object? _fixedStepDriver;
    private float _fixedAccumulator;
    private ulong _lastBegunFrame = ulong.MaxValue;

    /// <summary>
    /// Gets or sets the fixed simulation step duration in seconds.
    /// </summary>
    public float FixedDeltaTime { get; set; } = 1.0f / 60.0f;

    /// <summary>
    /// Gets or sets the maximum allowed frame delta time in seconds before clamping.
    /// </summary>
    public float MaxDeltaTime { get; set; } = 0.1f;

    /// <summary>
    /// Gets or sets the simulation time scale multiplier applied to <see cref="UnscaledDeltaTime"/>.
    /// </summary>
    public float TimeScale { get; set; } = 1.0f;

    /// <summary>
    /// Gets or sets a value indicating whether scaled simulation time is paused.
    /// </summary>
    public bool IsPaused { get; set; }

    /// <summary>
    /// Gets the scaled delta time for the current frame in seconds.
    /// </summary>
    public float DeltaTime { get; private set; }

    /// <summary>
    /// Gets the clamped unscaled delta time for the current frame in seconds.
    /// </summary>
    public float UnscaledDeltaTime { get; private set; }

    /// <summary>
    /// Gets the fractional interpolation factor in the range [0, 1] between the previous and next fixed simulation steps.
    /// </summary>
    public float FixedInterpolationAlpha { get; private set; }

    /// <summary>
    /// Gets the accumulated scaled simulation time in seconds.
    /// </summary>
    public double TotalTime { get; private set; }

    /// <summary>
    /// Gets the total number of fixed simulation steps executed since initialization.
    /// </summary>
    public ulong FixedStepIndex { get; private set; }

    /// <summary>
    /// Gets the frame index supplied to the most recent <see cref="BeginFrame(double, ulong)"/> call.
    /// </summary>
    public ulong FrameIndex { get; private set; }

    /// <summary>
    /// Gets the exponentially smoothed frames-per-second estimate derived from <see cref="UnscaledDeltaTime"/>.
    /// </summary>
    public float SmoothedFps { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a subsystem has claimed ownership of driving fixed-step consumption.
    /// </summary>
    public bool HasFixedStepDriver => _fixedStepDriver is not null;

    /// <summary>
    /// Determines whether the specified object is the active fixed-step driver.
    /// </summary>
    public bool IsFixedStepDriver(object owner) => ReferenceEquals(_fixedStepDriver, owner);

    /// <summary>
    /// Attempts to claim ownership of driving fixed-step consumption for the specified subsystem.
    /// </summary>
    public bool TryClaimFixedStepDriver(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (_fixedStepDriver is null || ReferenceEquals(_fixedStepDriver, owner))
        {
            _fixedStepDriver = owner;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Registers a callback invoked during each fixed simulation step, ordered by ascending <paramref name="order"/>.
    /// </summary>
    public void AddFixedStepCallback(Action<float> callback, int order = 0)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _callbacks.Add(new FixedStepCallbackEntry(order, callback));
        _callbacks.Sort(static (a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>
    /// Advances frame timing using a single clamp and accumulates scaled delta time for fixed-step consumption.
    /// </summary>
    public void BeginFrame(double rawDt) => BeginFrame(rawDt, FrameIndex + 1);

    /// <summary>
    /// Advances frame timing for the specified frame index, ignoring duplicate calls for the same host frame.
    /// </summary>
    public void BeginFrame(double rawDt, ulong frameIndex)
    {
        if (frameIndex != 0 && frameIndex == _lastBegunFrame)
            return;

        _lastBegunFrame = frameIndex;
        FrameIndex = frameIndex;

        float maxDt = MaxDeltaTime > 0f ? MaxDeltaTime : 0.1f;
        float clamped = (float)System.Math.Clamp(rawDt, 0.0, maxDt);
        UnscaledDeltaTime = clamped;
        DeltaTime = IsPaused ? 0f : clamped * TimeScale;
        TotalTime += DeltaTime;

        if (clamped > 0.0001f)
        {
            float instantFps = 1.0f / clamped;
            SmoothedFps = SmoothedFps <= 0f ? instantFps : SmoothedFps * 0.9f + instantFps * 0.1f;
        }

        if (DeltaTime > 0f && FixedDeltaTime > 0f)
        {
            _fixedAccumulator = System.Math.Min(_fixedAccumulator + DeltaTime, FixedDeltaTime * 4f);
            FixedInterpolationAlpha = System.Math.Clamp(_fixedAccumulator / FixedDeltaTime, 0f, 1f);
        }
        else if (FixedDeltaTime > 0f)
        {
            FixedInterpolationAlpha = System.Math.Clamp(_fixedAccumulator / FixedDeltaTime, 0f, 1f);
        }
        else
        {
            FixedInterpolationAlpha = 0f;
        }
    }

    /// <summary>
    /// Consumes a single fixed simulation step if sufficient time has accumulated and invokes all registered fixed-step callbacks.
    /// </summary>
    public bool TryConsumeFixedStep()
    {
        float fixedDt = FixedDeltaTime;
        if (fixedDt <= 0f || _fixedAccumulator < fixedDt)
        {
            FixedInterpolationAlpha = fixedDt > 0f ? System.Math.Clamp(_fixedAccumulator / fixedDt, 0f, 1f) : 0f;
            return false;
        }

        _fixedAccumulator -= fixedDt;
        FixedStepIndex++;
        FixedInterpolationAlpha = System.Math.Clamp(_fixedAccumulator / fixedDt, 0f, 1f);

        for (int i = 0; i < _callbacks.Count; i++)
        {
            _callbacks[i].Callback(fixedDt);
        }

        return true;
    }

    /// <summary>
    /// Publishes an externally driven fixed simulation step count and interpolation alpha, updating <see cref="FixedStepIndex"/> and <see cref="FixedInterpolationAlpha"/>.
    /// </summary>
    /// <param name="fixedStepCount">The cumulative number of fixed simulation steps executed by the external fixed-step driver.</param>
    /// <param name="interpolationAlpha">The normalized interpolation alpha in the range [0, 1] between the previous and next fixed simulation steps.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fixedStepCount"/> is negative.</exception>
    public void PublishFixedStep(long fixedStepCount, float interpolationAlpha)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fixedStepCount);
        FixedStepIndex = (ulong)fixedStepCount;
        FixedInterpolationAlpha = System.Math.Clamp(interpolationAlpha, 0f, 1f);
    }

    /// <summary>
    /// Resets the accumulated fixed-step remainder and interpolation alpha to zero.
    /// </summary>
    public void ResetAccumulator()
    {
        _fixedAccumulator = 0f;
        FixedInterpolationAlpha = 0f;
    }

    private readonly struct FixedStepCallbackEntry(int order, Action<float> callback)
    {
        public readonly int Order = order;
        public readonly Action<float> Callback = callback;
    }
}
