using System.Numerics;

namespace Aibou.Rendering;

/// <summary>Marker contract for caller-owned per-view dynamic-lighting state consumed by renderer features.</summary>
public interface IDynamicLightingState
{
    /// <summary>Rebases world-relative dynamic-lighting history by a local-space origin shift.</summary>
    void ShiftOrigin(Vector3 localShiftDelta);
}
