namespace Aibou.Content.Cooking;

/// <summary>
/// Carries source, destination, and target-platform parameters for a single <see cref="IAssetCooker.CookAsync"/> invocation.
/// </summary>
public sealed class AssetCookContext
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AssetCookContext"/> class.
    /// </summary>
    /// <param name="sourcePath">The full file-system path to the authoring asset.</param>
    /// <param name="sourceRelativePath">The forward-slash-normalized relative path of the authoring asset.</param>
    /// <param name="outputPath">The full file-system path to write the cooked asset.</param>
    /// <param name="outputRelativePath">The forward-slash-normalized relative path of the cooked asset.</param>
    /// <param name="targetPlatform">The logical target platform identifier (for example, <c>"windows"</c>, <c>"linux"</c>, or <c>"web"</c>).</param>
    /// <param name="forceRebuild">Whether cooker-local optimizations should be bypassed. The pipeline itself always invokes the registered cooker.</param>
    /// <param name="properties">Optional key-value cooking settings supplied by the build tool or caller and included by the cache owner in its key.</param>
    /// <param name="aggregateInputs">Resolved dependency assets declared by the cooker as aggregate inputs.</param>
    public AssetCookContext(
        string sourcePath,
        string sourceRelativePath,
        string outputPath,
        string outputRelativePath,
        string targetPlatform = "default",
        bool forceRebuild = false,
        IReadOnlyDictionary<string, string>? properties = null,
        IReadOnlyList<AssetCookAggregateInput>? aggregateInputs = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRelativePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRelativePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPlatform);

        SourcePath = sourcePath;
        SourceRelativePath = sourceRelativePath;
        OutputPath = outputPath;
        OutputRelativePath = outputRelativePath;
        TargetPlatform = targetPlatform;
        ForceRebuild = forceRebuild;
        Properties = properties;
        AggregateInputs = aggregateInputs ?? Array.Empty<AssetCookAggregateInput>();
    }

    /// <summary>Gets the full file-system path to the authoring asset.</summary>
    public string SourcePath { get; }

    /// <summary>Gets the forward-slash-normalized relative path of the authoring asset.</summary>
    public string SourceRelativePath { get; }

    /// <summary>Gets the full file-system path to write the cooked asset.</summary>
    public string OutputPath { get; }

    /// <summary>Gets the forward-slash-normalized relative path of the cooked asset.</summary>
    public string OutputRelativePath { get; }

    /// <summary>Gets the logical target platform identifier.</summary>
    public string TargetPlatform { get; }

    /// <summary>Gets a value indicating whether cooker-local optimizations should be bypassed.</summary>
    public bool ForceRebuild { get; }

    /// <summary>Gets optional caller-supplied cooking settings.</summary>
    public IReadOnlyDictionary<string, string>? Properties { get; }

    /// <summary>Gets the resolved dependency assets declared by the cooker as aggregate inputs.</summary>
    public IReadOnlyList<AssetCookAggregateInput> AggregateInputs { get; }
}
