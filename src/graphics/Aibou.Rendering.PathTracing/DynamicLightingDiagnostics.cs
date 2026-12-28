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
    ulong GeometryRevision)
{
    /// <summary>Instances kept in transport with stock shading or rest-pose geometry in place of what they author.</summary>
    public int ApproximateInstanceCount { get; init; }

    /// <summary>Virtual-geometry instances traced at reduced detail.</summary>
    public int CoarseVirtualGeometryCount { get; init; }
    /// <summary>Bound pose or transform updates that reused the material and primitive tables.</summary>
    public int GeometryRefits { get; init; }
    /// <summary>Hardware BLAS or compute BVH refits submitted for this view.</summary>
    public int GpuRefits { get; init; }
    /// <summary>Consecutive available GPU history frames, capped by the history window, not a pixel count.</summary>
    public uint GpuHistoryFrames { get; init; }
}
