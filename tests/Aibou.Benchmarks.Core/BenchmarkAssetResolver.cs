namespace Aibou.Benchmarks.Core;

/// <summary>
/// Resolves optional repository assets relative to <see cref="AppContext.BaseDirectory"/> without
/// embedding machine-specific absolute filesystem paths.
/// </summary>
public static class BenchmarkAssetResolver
{
    /// <summary>
    /// Searches upward from <see cref="AppContext.BaseDirectory"/> for <c>assets/&lt;relativePath&gt;</c>
    /// and returns the resolved path if present, or <see langword="null"/> otherwise.
    /// </summary>
    public static string? TryFindRepoAsset(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "assets", relativePath);
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
