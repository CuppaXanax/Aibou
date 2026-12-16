using Aibou.Content;

namespace Aibou.Levels;

/// <summary>
/// Prepares streaming mutations that acquire resources at commit and transfer their release action to the level instance.
/// </summary>
public interface IStreamingLevelResourceFeature : ILevelEntityFeature
{
    /// <summary>
    /// Resolves immutable inputs during preparation and returns a mutation that acquires resources only when committed.
    /// </summary>
    /// <param name="desc">The entity descriptor.</param>
    /// <param name="content">The optional content manager.</param>
    /// <param name="cancellationToken">The preparation cancellation token.</param>
    /// <returns>A prepared mutation with its per-instance release callback.</returns>
    ValueTask<LevelFeatureMutation> PrepareWithOwnershipAsync(
        LevelEntityDesc desc,
        IContentManager? content,
        CancellationToken cancellationToken);
}
