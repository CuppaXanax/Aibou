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
    /// <param name="targetPlatform">The logical target platform identifier (for example, <c>"default"</c>, <c>"windows"</c>, or <c>"browser-wasm"</c>).</param>
    /// <param name="forceRebuild">Whether to cook even when the output appears up to date.</param>
    /// <param name="properties">Optional key-value cooking options supplied by the build tool or caller.</param>
    public AssetCookContext(
        string sourcePath,
        string sourceRelativePath,
        string outputPath,
        string outputRelativePath,
        string targetPlatform = "default",
        bool forceRebuild = false,
        IReadOnlyDictionary<string, string>? properties = null)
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

    /// <summary>Gets a value indicating whether incremental up-to-date checks should be bypassed.</summary>
    public bool ForceRebuild { get; }

    /// <summary>Gets optional caller-supplied cooking properties.</summary>
    public IReadOnlyDictionary<string, string>? Properties { get; }
}
