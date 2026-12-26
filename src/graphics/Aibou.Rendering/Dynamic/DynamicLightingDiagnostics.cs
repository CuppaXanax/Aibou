namespace Aibou.Rendering.Dynamic;

/// <summary>Snapshot of real-time dynamic GI transport, streaming cache, reflection, history, and deformation diagnostics.</summary>
public readonly record struct DynamicLightingDiagnostics(
    int ActiveProbes,
    int ProbeHits,
    int ProbeUpdates,
    int ProbeEvictions,
    int MultiBounceHits,
    int Cascade0Hits,
    int Cascade1Hits,
    int Cascade2Hits,
    int HistoryAccepted,
    int HistoryRejected,
    int ScreenHits,
    int PlanarHits,
    int TracedHits,
    int ReflectionMisses,
    int AnimatedTriangleCount,
    int UnsupportedInstanceCount,
    ulong GpuResidentBytes,
    ulong SceneRevision,
    ulong GeometryRevision);
