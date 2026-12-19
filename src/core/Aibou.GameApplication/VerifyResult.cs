namespace Aibou.GameApplication;

internal sealed record VerifyResult(
    string Mode,
    bool Passed,
    int Frames,
    double DurationMs,
    string? FirstPixel,
    IReadOnlyList<VerifyCheck> Checks,
    string? Error);
