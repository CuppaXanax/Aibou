namespace Aibou.Cinematics.Movie;

/// <summary>Summary of one completed or resumed export.</summary>
public sealed record MovieExportResult(string ManifestPath, string AudioPath, long RenderedFrames, long ResumedFrames, IReadOnlyList<string> FramePaths)
{
    /// <summary>Output paths and completion counts keyed by camera, pass, and output name.</summary>
    public IReadOnlyList<MovieOutputResult> Outputs { get; init; } = Array.Empty<MovieOutputResult>();
}
