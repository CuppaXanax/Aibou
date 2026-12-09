namespace Aibou.Runtime;

/// <summary>
/// Tracks scaled and unscaled frame timing, fixed-timestep interpolation alpha, and rolling frame rate for the runtime loop.
/// </summary>
public sealed class GameClock
{
    public float UnscaledDeltaTime { get; internal set; }
    public float DeltaTime { get; internal set; }
    public float FixedDeltaTime { get; set; } = 1.0f / 60.0f;
    public float MaxDeltaTime { get; set; } = 0.1f;
    public float TimeScale { get; set; } = 1.0f;
    public float FixedInterpolationAlpha { get; internal set; }
    public double TotalTimeSeconds { get; internal set; }
    public ulong FrameIndex { get; internal set; }
    public float SmoothedFps { get; internal set; }

    internal void Advance(double rawDeltaSeconds, ulong frameIndex)
    {
        float clamped = (float)System.Math.Clamp(rawDeltaSeconds, 0.0, MaxDeltaTime);
        UnscaledDeltaTime = clamped;
        DeltaTime = clamped * TimeScale;
        TotalTimeSeconds += DeltaTime;
        FrameIndex = frameIndex;

        if (clamped > 0.0001f)
        {
            float instantFps = 1.0f / clamped;
            SmoothedFps = SmoothedFps <= 0f ? instantFps : SmoothedFps * 0.9f + instantFps * 0.1f;
        }
    }
}
