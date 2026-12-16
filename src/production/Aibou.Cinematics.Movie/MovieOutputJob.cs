namespace Aibou.Cinematics.Movie;

/// <summary>Names one camera and render pass whose output is produced by a movie export.</summary>
public sealed record MovieOutputJob
{
    /// <summary>Safe output-folder name; empty writes to the export root for the legacy single-output case.</summary>
    public required string OutputName { get; init; }
    /// <summary>Camera capability identifier passed to the sample evaluator.</summary>
    public required string CameraName { get; init; }
    /// <summary>Render-pass capability identifier passed to the sample evaluator.</summary>
    public required string RenderPassName { get; init; }

    /// <summary>Single-view default output.</summary>
    public static MovieOutputJob Default { get; } = new() { OutputName = string.Empty, CameraName = "main", RenderPassName = "beauty" };

    internal static IReadOnlyList<MovieOutputJob> DefaultJobs { get; } = Array.AsReadOnly([Default]);
}
