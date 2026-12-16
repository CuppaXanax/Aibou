namespace Aibou.Cinematics.Movie;

/// <summary>Summary of one completed or resumed export.</summary>
public sealed record MovieExportResult(string ManifestPath, string AudioPath, long RenderedFrames, long ResumedFrames, IReadOnlyList<string> FramePaths);
