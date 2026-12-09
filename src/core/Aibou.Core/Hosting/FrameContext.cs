using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Carries per-frame timing, cancellation state, and the transient <see cref="LinearArena"/> through the host execution pipeline.
/// Allocated once at startup and reused every frame without managed allocations.
/// </summary>
public sealed class FrameContext
{
    public ulong FrameIndex { get; internal set; }
    public double DeltaTimeSeconds { get; internal set; }
    public double TotalTimeSeconds { get; internal set; }
    public LinearArena FrameArena { get; }
    public bool ShouldExit { get; set; }

    public FrameContext(LinearArena frameArena)
    {
        FrameArena = frameArena;
    }
}
