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
    /// <summary>Gets or sets the total time seconds.</summary>
    public double TotalTimeSeconds { get; internal set; }
    /// <summary>Gets the frame arena.</summary>
    public LinearArena FrameArena { get; }
    /// <summary>Gets or sets the should exit.</summary>
    public bool ShouldExit { get; set; }

    /// <summary>Initializes a new instance of <see cref="FrameContext"/>.</summary>
    public FrameContext(LinearArena frameArena)
    {
        FrameArena = frameArena;
    }
}
