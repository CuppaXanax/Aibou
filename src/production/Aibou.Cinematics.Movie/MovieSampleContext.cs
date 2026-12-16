namespace Aibou.Cinematics.Movie;

/// <summary>One deterministic temporal sample requested from the caller's evaluator.</summary>
public readonly record struct MovieSampleContext(
    long FrameIndex,
    Aibou.Core.Time.FrameRate FrameRate,
    int SubframeIndex,
    int SubframeCount,
    int SpatialSampleIndex,
    int SpatialSampleCount,
    float SpatialOffsetX,
    float SpatialOffsetY,
    double TimeSeconds,
    bool IsCut,
    bool IsWarmup,
    bool ResetHistory);
