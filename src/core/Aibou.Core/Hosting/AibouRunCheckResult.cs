namespace Aibou.Core.Hosting;

/// <summary>Describes the outcome and optional first RGBA pixel of a run check.</summary>
public readonly record struct AibouRunCheckResult(bool Passed, string Detail, string? FirstPixel = null);
