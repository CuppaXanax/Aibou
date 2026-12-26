namespace Aibou.Rendering.PostProcess;

internal readonly record struct SmaaSearchResult(
    float NegativeSpan,
    float PositiveSpan,
    float CrossingCount,
    float Coverage);
