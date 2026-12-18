namespace Aibou.Content.Cooking;

/// <summary>
/// Defines a pluggable asset cooker that transforms a diffable authoring asset (such as <c>.aiboulvl.json</c>)
/// into an optimized cooked runtime representation (such as <c>.aiboulvl</c>).
/// </summary>
public interface IAssetCooker
{
    /// <summary>Gets the stable asset kind used when validating references.</summary>
    string AssetType => "unknown";

    /// <summary>Gets the cooker implementation version included in incremental cache keys.</summary>
    int Version => 1;

    /// <summary>
    /// Gets the human-readable name of this cooker for diagnostics and build reports.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Determines whether this cooker handles the asset at <paramref name="sourcePath"/>.
    /// </summary>
    /// <param name="sourcePath">The source file path or relative URI.</param>
    /// <returns><see langword="true"/> if this cooker can cook <paramref name="sourcePath"/>; otherwise <see langword="false"/>.</returns>
    bool CanCook(string sourcePath);

    /// <summary>
    /// Maps a source-relative authoring asset path to its corresponding output-relative cooked asset path.
    /// </summary>
    /// <param name="sourceRelativePath">The forward-slash-normalized relative path of the authoring asset.</param>
    /// <returns>The forward-slash-normalized relative path of the cooked output asset.</returns>
    string GetCookedRelativePath(string sourceRelativePath);

    /// <summary>Returns external asset references in deterministic source order.</summary>
    IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes);

    /// <summary>
    /// Cooks the authoring asset described by <paramref name="context"/> and writes the cooked artifact to <see cref="AssetCookContext.OutputPath"/>.
    /// </summary>
    /// <param name="context">The source, output, and target-platform parameters for this cook operation.</param>
    /// <param name="cancellationToken">A token to cancel the cook operation.</param>
    /// <returns>A summary of the cooked artifact sizes and status.</returns>
    ValueTask<AssetCookResult> CookAsync(AssetCookContext context, CancellationToken cancellationToken = default);
}
