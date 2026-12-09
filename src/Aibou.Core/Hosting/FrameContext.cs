using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Per-frame mutable context passed through compiled middleware and subsystem pipelines.
/// Pre-allocated once by AibouHost and reused every frame (0 managed allocations).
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
