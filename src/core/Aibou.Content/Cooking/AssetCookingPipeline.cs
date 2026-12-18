using Aibou.ComponentModel;

namespace Aibou.Content.Cooking;

/// <summary>
/// Orchestrates registered <see cref="IAssetCooker"/> implementations. Incremental cache policy belongs to
/// the caller because it depends on target and dependency hashes, not filesystem timestamps.
/// </summary>
public sealed class AssetCookingPipeline
{
    private readonly List<IAssetCooker> _cookers = [];

    /// <summary>
    /// Gets the registered asset cookers in registration order.
    /// </summary>
    public IReadOnlyList<IAssetCooker> Cookers => _cookers;

    /// <summary>
    /// Registers an <see cref="IAssetCooker"/> with this pipeline.
    /// </summary>
    /// <param name="cooker">The cooker to register.</param>
    /// <returns>This <see cref="AssetCookingPipeline"/> for fluent chaining.</returns>
    public AssetCookingPipeline Register(IAssetCooker cooker)
    {
        ArgumentNullException.ThrowIfNull(cooker);
        _cookers.Add(cooker);
        return this;
    }

    /// <summary>
    /// Finds the first registered <see cref="IAssetCooker"/> that handles <paramref name="sourcePath"/>, or <see langword="null"/> if none matches.
    /// </summary>
    public IAssetCooker? FindCooker(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        for (int i = 0; i < _cookers.Count; i++)
        {
            if (_cookers[i].CanCook(sourcePath))
            {
                return _cookers[i];
            }
        }

        return null;
    }

    /// <summary>
    /// Cooks a single authoring file from <paramref name="sourceRoot"/> into <paramref name="outputRoot"/>.
    /// This method always invokes the registered cooker; callers that cache results must do so using content hashes.
    /// </summary>
    public async ValueTask<AssetCookResult> CookFileAsync(
        string sourceRoot,
        string sourceFilePath,
        string outputRoot,
        string targetPlatform = "default",
        bool forceRebuild = false,
        IReadOnlyDictionary<string, string>? properties = null,
        IReadOnlyList<AssetCookAggregateInput>? aggregateInputs = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPlatform);

        string fullSourceRoot = Path.GetFullPath(sourceRoot);
        string fullSourceFile = Path.GetFullPath(sourceFilePath);
        string fullOutputRoot = Path.GetFullPath(outputRoot);

        IAssetCooker cooker = FindCooker(fullSourceFile)
            ?? throw new InvalidOperationException($"No IAssetCooker registered for '{fullSourceFile}'.");

        string sourceRelative = Path.GetRelativePath(fullSourceRoot, fullSourceFile).Replace('\\', '/');
        string outputRelative = cooker.GetCookedRelativePath(sourceRelative).Replace('\\', '/');
        string fullOutputPath = Path.GetFullPath(Path.Combine(fullOutputRoot, outputRelative.Replace('/', Path.DirectorySeparatorChar)));

        string? outDir = Path.GetDirectoryName(fullOutputPath);
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var context = new AssetCookContext(
            fullSourceFile,
            sourceRelative,
            fullOutputPath,
            outputRelative,
            targetPlatform,
            forceRebuild,
            properties,
            aggregateInputs);

        return await cooker.CookAsync(context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cooks every generated asset reference relative to <paramref name="sourceRoot"/>.</summary>
    public async ValueTask<IReadOnlyList<AssetCookResult>> CookReferencesAsync(
        ReadOnlyMemory<GeneratedAssetReference> references,
        string sourceRoot,
        string outputRoot,
        string targetPlatform = "default",
        bool forceRebuild = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPlatform);
        string fullSourceRoot = Path.GetFullPath(sourceRoot);
        string rootPrefix = Path.EndsInDirectorySeparator(fullSourceRoot)
            ? fullSourceRoot
            : fullSourceRoot + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var results = new List<AssetCookResult>(references.Length);
        var seen = new HashSet<string>(comparison == StringComparison.OrdinalIgnoreCase
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        GeneratedAssetReference[] referenceArray = references.ToArray();
        foreach (GeneratedAssetReference reference in referenceArray)
        {
            string relative = reference.Path.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative) ||
                (relative.Length >= 2 && char.IsLetter(relative[0]) && relative[1] == ':'))
            {
                throw new InvalidDataException($"Generated asset reference '{reference.Path}' must be relative to the source root.");
            }

            string fullPath = Path.GetFullPath(Path.Combine(fullSourceRoot, relative));
            if (!fullPath.StartsWith(rootPrefix, comparison))
            {
                throw new InvalidDataException($"Generated asset reference '{reference.Path}' escapes the source root.");
            }

            if (!seen.Add(fullPath))
            {
                continue;
            }

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"Generated asset reference '{reference.Path}' was not found.", fullPath);
            }

            results.Add(await CookFileAsync(
                fullSourceRoot,
                fullPath,
                outputRoot,
                targetPlatform,
                forceRebuild,
                cancellationToken: cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>
    /// Recursively discovers all registered authoring assets under <paramref name="sourceRoot"/> in deterministic path order
    /// and invokes their cookers.
    /// </summary>
    public async ValueTask<IReadOnlyList<AssetCookResult>> CookDirectoryAsync(
        string sourceRoot,
        string outputRoot,
        string targetPlatform = "default",
        bool forceRebuild = false,
        IReadOnlyDictionary<string, string>? properties = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPlatform);

        string fullSourceRoot = Path.GetFullPath(sourceRoot);
        if (!Directory.Exists(fullSourceRoot))
        {
            throw new DirectoryNotFoundException($"Source asset directory '{fullSourceRoot}' does not exist.");
        }

        string[] files = Directory.GetFiles(fullSourceRoot, "*", SearchOption.AllDirectories);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        var results = new List<AssetCookResult>();
        for (int i = 0; i < files.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FindCooker(files[i]) is null)
            {
                continue;
            }

            AssetCookResult result = await CookFileAsync(
                fullSourceRoot,
                files[i],
                outputRoot,
                targetPlatform,
                forceRebuild,
                properties,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            results.Add(result);
        }

        return results;
    }
}
