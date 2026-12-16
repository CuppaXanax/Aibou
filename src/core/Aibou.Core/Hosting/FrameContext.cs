using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Carries per-frame timing, cancellation state, and the transient <see cref="LinearArena"/> through the host execution pipeline.
/// Allocated once at startup and reused every frame without managed allocations.
/// </summary>
public sealed class FrameContext
{
    /// <summary>Gets or sets the frame index.</summary>
    public ulong FrameIndex { get; internal set; }
    /// <summary>Gets or sets the delta time seconds.</summary>
    public double DeltaTimeSeconds { get; internal set; }
    /// <summary>Gets the unclamped wall-clock delta.</summary>
    public double WallClockDeltaTimeSeconds { get; internal set; }
    /// <summary>Gets the scaled simulation delta.</summary>
    public float SimulationDeltaTimeSeconds { get; internal set; }
    /// <summary>Gets the fixed-step duration.</summary>
    public float FixedDeltaTimeSeconds { get; internal set; }
    /// <summary>Gets the render delta.</summary>
    public float RenderDeltaTimeSeconds { get; internal set; }
    /// <summary>Gets the animation delta.</summary>
    public float AnimationDeltaTimeSeconds { get; internal set; }
    /// <summary>Gets unclamped elapsed seconds for network catch-up, independent of simulation scaling.</summary>
    public double NetworkDeltaTimeSeconds => WallClockDeltaTimeSeconds;
    /// <summary>Gets the fixed-step interpolation alpha.</summary>
    public float FixedInterpolationAlpha { get; internal set; }
    /// <summary>Gets or sets the total time seconds.</summary>
    public double TotalTimeSeconds { get; internal set; }
    /// <summary>Gets the frame arena.</summary>
    public LinearArena FrameArena { get; }
    /// <summary>Gets or sets the should exit.</summary>
    public bool ShouldExit { get; set; }

    /// <summary>Returns seconds for a timing domain, or the dimensionless alpha for interpolation.</summary>
    public double GetDeltaTime(Aibou.Core.Time.TimeDomain domain) => domain switch
    {
        Aibou.Core.Time.TimeDomain.Real => WallClockDeltaTimeSeconds,
        Aibou.Core.Time.TimeDomain.Unscaled => RenderDeltaTimeSeconds,
        Aibou.Core.Time.TimeDomain.Simulation => SimulationDeltaTimeSeconds,
        Aibou.Core.Time.TimeDomain.Fixed => FixedDeltaTimeSeconds,
        Aibou.Core.Time.TimeDomain.Interpolation => FixedInterpolationAlpha,
        Aibou.Core.Time.TimeDomain.Animation => AnimationDeltaTimeSeconds,
        Aibou.Core.Time.TimeDomain.Network => NetworkDeltaTimeSeconds,
        _ => throw new ArgumentOutOfRangeException(nameof(domain))
    };

    /// <summary>Initializes a new instance of <see cref="FrameContext"/>.</summary>
    public FrameContext(LinearArena frameArena)
    {
        FrameArena = frameArena;
    }
}
