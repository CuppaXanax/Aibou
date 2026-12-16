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

    private int _maxCatchUpSteps = 4;
    private float _fixedDeltaTime = 1.0f / 60.0f;
    private float _maxDeltaTime = 0.1f;
    private float _timeScale = 1.0f;
    private float _smoothingFactor = 0.1f;

    /// <summary>Maximum number of fixed steps to retain after a slow frame. Excess seconds contribute to <see cref="DroppedFixedTime"/>.</summary>
    public int MaxCatchUpSteps
    {
        get => _maxCatchUpSteps;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxCatchUpSteps = value;
        }
    }

    /// <summary>Gets or sets the fixed simulation step duration in seconds.</summary>
    public float FixedDeltaTime
    {
        get => _fixedDeltaTime;
        set => _fixedDeltaTime = ValidatePositiveFinite(value, nameof(value));
    }

    /// <summary>
    /// Gets or sets the maximum allowed frame delta time in seconds before clamping.
    /// </summary>
    public float MaxDeltaTime
    {
        get => _maxDeltaTime;
        set => _maxDeltaTime = ValidatePositiveFinite(value, nameof(value));
    }

    /// <summary>
    /// Gets or sets the simulation time scale multiplier applied to <see cref="UnscaledDeltaTime"/>.
    /// </summary>
    public float TimeScale
    {
        get => _timeScale;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Time scale must be finite and non-negative.");
            }

            _timeScale = value;
        }
    }

    /// <summary>Gets or sets the fraction of a new FPS sample applied to the smoothed value.</summary>
    public float SmoothingFactor
    {
        get => _smoothingFactor;
        set
        {
            if (!float.IsFinite(value) || value <= 0f || value > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "Smoothing factor must be in (0, 1].");
            }

            _smoothingFactor = value;
        }
    }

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

    /// <summary>Gets the unclamped host delta supplied to the last frame.</summary>
    public double RawDeltaTime { get; private set; }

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

    /// <summary>Gets the remaining fixed-step accumulator in seconds.</summary>
    public float FixedAccumulator => _fixedAccumulator;

    /// <summary>Gets the amount of fixed simulation time discarded by catch-up limits.</summary>
    public double DroppedFixedTime { get; private set; }

    /// <summary>Gets the current delta represented by a named timing domain.</summary>
    public double GetDelta(TimeDomain domain) => domain switch
    {
        TimeDomain.Real => RawDeltaTime,
        TimeDomain.Unscaled => UnscaledDeltaTime,
        TimeDomain.Simulation => DeltaTime,
        TimeDomain.Fixed => FixedDeltaTime,
        TimeDomain.Interpolation => FixedInterpolationAlpha,
        TimeDomain.Animation => DeltaTime,
        TimeDomain.Network => UnscaledDeltaTime,
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };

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
        {
            return;
        }

        if (!double.IsFinite(rawDt) || rawDt < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(rawDt), "Frame delta must be finite and non-negative.");
        }

        _lastBegunFrame = frameIndex;
        FrameIndex = frameIndex;
        RawDeltaTime = rawDt;
        float maxDt = MaxDeltaTime;
        float clamped = (float)System.Math.Clamp(rawDt, 0.0, maxDt);
        UnscaledDeltaTime = clamped;
        DeltaTime = IsPaused ? 0f : clamped * TimeScale;
        TotalTime += DeltaTime;

        if (clamped > 0.0001f)
        {
            float instantFps = 1.0f / clamped;
            SmoothedFps = SmoothedFps <= 0f ? instantFps : SmoothedFps * (1f - SmoothingFactor) + instantFps * SmoothingFactor;
        }

        if (DeltaTime > 0f && FixedDeltaTime > 0f)
        {
            float accumulated = _fixedAccumulator + DeltaTime;
            float maximum = FixedDeltaTime * MaxCatchUpSteps;
            if (accumulated > maximum)
            {
                DroppedFixedTime += accumulated - maximum;
                accumulated = maximum;
            }
            _fixedAccumulator = accumulated;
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
    [Diagnostics.Deterministic, Diagnostics.AllocationFree]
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

    /// <summary>Consumes up to <paramref name="maxSteps"/> accumulated fixed steps.</summary>
    public int ConsumeFixedSteps(int maxSteps)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSteps);
        int count = 0;
        while (count < maxSteps && TryConsumeFixedStep())
        {
            count++;
        }

        return count;
    }

    /// <summary>Discards accumulated fixed time beyond the supplied catch-up limit.</summary>
    public void DropExcessFixedTime(float maxAccumulatorSeconds)
    {
        if (!float.IsFinite(maxAccumulatorSeconds) || maxAccumulatorSeconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAccumulatorSeconds));
        }

        if (_fixedAccumulator > maxAccumulatorSeconds)
        {
            DroppedFixedTime += _fixedAccumulator - maxAccumulatorSeconds;
            _fixedAccumulator = maxAccumulatorSeconds;
            FixedInterpolationAlpha = FixedDeltaTime > 0f
                ? System.Math.Clamp(_fixedAccumulator / FixedDeltaTime, 0f, 1f)
                : 0f;
        }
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

    private static float ValidatePositiveFinite(float value, string name)
    {
        if (!float.IsFinite(value) || value <= 0f)
        {
            throw new ArgumentOutOfRangeException(name, "Value must be finite and greater than zero.");
        }

        return value;
    }

    private readonly struct FixedStepCallbackEntry(int order, Action<float> callback)
    {
        public readonly int Order = order;
        public readonly Action<float> Callback = callback;
    }
}
