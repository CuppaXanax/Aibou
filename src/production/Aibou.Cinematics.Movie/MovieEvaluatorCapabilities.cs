using System.Collections.Frozen;

namespace Aibou.Cinematics.Movie;

/// <summary>Immutable camera and render-pass names supported by a sample evaluator.</summary>
public sealed class MovieEvaluatorCapabilities
{
    private static readonly FrozenSet<string> DefaultCameras = new[] { "main" }.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> DefaultPasses = new[] { "beauty" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Default single-view capability set for existing evaluators.</summary>
    public static MovieEvaluatorCapabilities Default { get; } = new(DefaultCameras, DefaultPasses);

    /// <summary>Creates a capability declaration using exact, ordinal name matching.</summary>
    public MovieEvaluatorCapabilities(IEnumerable<string> cameraNames, IEnumerable<string> renderPassNames)
        : this(ToSet(cameraNames, nameof(cameraNames)), ToSet(renderPassNames, nameof(renderPassNames)))
    {
    }

    private MovieEvaluatorCapabilities(FrozenSet<string> cameras, FrozenSet<string> passes)
    {
        CameraNames = cameras;
        RenderPassNames = passes;
    }

    /// <summary>Camera identifiers the evaluator can sample.</summary>
    public IReadOnlySet<string> CameraNames { get; }
    /// <summary>Render-pass identifiers the evaluator can sample.</summary>
    public IReadOnlySet<string> RenderPassNames { get; }

    internal bool Supports(MovieOutputJob job) => CameraNames.Contains(job.CameraName) && RenderPassNames.Contains(job.RenderPassName);

    private static FrozenSet<string> ToSet(IEnumerable<string> names, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(names, parameterName);
        string[] values = names.ToArray();
        if (values.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("Capability names cannot be empty or whitespace.", parameterName);
        }

        return values.ToFrozenSet(StringComparer.Ordinal);
    }
}
