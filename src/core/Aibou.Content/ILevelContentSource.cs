namespace Aibou.Content;

/// <summary>Provides level-scoped lifetime management for content bundles.</summary>
public interface ILevelContentSource
{
    /// <summary>Ensures the bundles required by a level are available before the level is loaded.</summary>
    Task PrefetchLevelAsync(string levelUri, CancellationToken cancellationToken = default);

    /// <summary>Releases one outstanding level reference and its bundles when no longer needed.</summary>
    void ReleaseLevel(string levelUri);
}
