using Aibou.Core.Time;

namespace Aibou.Runtime;

/// <summary>
/// Provides a runtime facade over <see cref="SimulationClock"/> for scaled and unscaled frame timing, fixed-timestep interpolation alpha, and rolling frame rate.
/// </summary>
public sealed class GameClock
{
    private readonly SimulationClock _clock;

    /// <summary>
    /// Initializes a new <see cref="GameClock"/> backed by the specified <see cref="SimulationClock"/>.
    /// </summary>
    public GameClock(SimulationClock clock)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>
    /// Initializes a standalone <see cref="GameClock"/> backed by a new <see cref="SimulationClock"/>.
    /// </summary>
    public GameClock() : this(new SimulationClock()) { }

    /// <summary>
    /// Gets the underlying <see cref="SimulationClock"/> instance.
    /// </summary>
    public SimulationClock SimulationClock => _clock;

    /// <summary>Gets the unscaled delta time.</summary>
    public float UnscaledDeltaTime => _clock.UnscaledDeltaTime;
    /// <summary>Gets the raw wall-clock delta before clamping.</summary>
    public double RawDeltaTime => _clock.RawDeltaTime;
    /// <summary>Gets the delta time.</summary>
    public float DeltaTime => _clock.DeltaTime;
    /// <summary>Gets or sets the fixed delta time.</summary>
    public float FixedDeltaTime { get => _clock.FixedDeltaTime; set => _clock.FixedDeltaTime = value; }
    /// <summary>Gets or sets the max delta time.</summary>
    public float MaxDeltaTime { get => _clock.MaxDeltaTime; set => _clock.MaxDeltaTime = value; }
    /// <summary>Gets or sets the time scale.</summary>
    public float TimeScale { get => _clock.TimeScale; set => _clock.TimeScale = value; }
    /// <summary>Gets or sets the is paused.</summary>
    public bool IsPaused { get => _clock.IsPaused; set => _clock.IsPaused = value; }
    /// <summary>Gets the fixed interpolation alpha.</summary>
    public float FixedInterpolationAlpha => _clock.FixedInterpolationAlpha;
    /// <summary>Gets the total time seconds.</summary>
    public double TotalTimeSeconds => _clock.TotalTime;
    /// <summary>Gets the frame index.</summary>
    public ulong FrameIndex => _clock.FrameIndex;
    /// <summary>Gets the smoothed FPS.</summary>
    public float SmoothedFps => _clock.SmoothedFps;
    /// <summary>Gets or sets the FPS smoothing factor.</summary>
    public float SmoothingFactor { get => _clock.SmoothingFactor; set => _clock.SmoothingFactor = value; }
    /// <summary>Gets the fixed time discarded by catch-up limits.</summary>
    public double DroppedFixedTime => _clock.DroppedFixedTime;
    /// <summary>Gets the current delta for a named time domain.</summary>
    public double GetDelta(Aibou.Core.Time.TimeDomain domain) => _clock.GetDelta(domain);

    internal void Advance(double rawDeltaSeconds, ulong frameIndex) =>
        _clock.BeginFrame(rawDeltaSeconds, frameIndex);
}
