using Aibou.Content.Cooking;

namespace Aibou.Levels;

/// <summary>
/// Cooks diffable JSON authoring level documents (<c>.aiboulvl.json</c>) into compact binary MemoryPack runtime levels (<c>.aiboulvl</c>).
/// </summary>
public sealed class LevelCooker : IAssetCooker
{
    /// <summary>
    /// The canonical file extension for diffable JSON authoring level documents.
    /// </summary>
    public const string AuthoringExtension = ".aiboulvl.json";

    /// <summary>
    /// The canonical file extension for cooked binary MemoryPack runtime level documents.
    /// </summary>
    public const string CookedExtension = ".aiboulvl";

    /// <inheritdoc />
    public string Name => nameof(LevelCooker);

    /// <inheritdoc />
    public string AssetType => "level";

    /// <inheritdoc />
    public int Version => 1;

    /// <inheritdoc />
    public bool CanCook(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        return sourcePath.EndsWith(AuthoringExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public string GetCookedRelativePath(string sourceRelativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRelativePath);
        if (sourceRelativePath.EndsWith(AuthoringExtension, StringComparison.OrdinalIgnoreCase))
        {
            return string.Concat(sourceRelativePath.AsSpan(0, sourceRelativePath.Length - AuthoringExtension.Length), CookedExtension);
        }

        return Path.ChangeExtension(sourceRelativePath, CookedExtension);
    }

    /// <summary>
    /// Cooks UTF-8 JSON authoring level bytes directly into cooked binary MemoryPack <c>.aiboulvl</c> bytes in memory.
    /// </summary>
    /// <param name="utf8Json">The UTF-8 encoded <c>.aiboulvl.json</c> bytes.</param>
    /// <returns>The cooked binary MemoryPack <c>.aiboulvl</c> bytes.</returns>
    public static byte[] CookBytes(ReadOnlySpan<byte> utf8Json)
    {
        LevelDocument document = LevelLoader.DeserializeJson(utf8Json);
        if (document.Version != 1)
        {
            throw new InvalidDataException($"Unsupported level document schema version {document.Version}; expected version 1.");
        }

        return LevelLoader.Serialize(document);
    }

    /// <inheritdoc />
    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        LevelDocument document = LevelLoader.DeserializeJson(sourceBytes);
        return document.Entities
            .Where(static entity => !string.IsNullOrWhiteSpace(entity.Model))
            .Select(static entity => new AssetCookDependency(entity.Model!, "model"))
            .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
            .ToArray();
    }

    /// <inheritdoc />
    public async ValueTask<AssetCookResult> CookAsync(AssetCookContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        byte[] cookedBytes = CookBytes(sourceBytes);

        string tempPath = context.OutputPath + ".tmp";
        await File.WriteAllBytesAsync(tempPath, cookedBytes, cancellationToken).ConfigureAwait(false);
        File.Move(tempPath, context.OutputPath, overwrite: true);

        return new AssetCookResult(
            context.SourceRelativePath,
            context.OutputRelativePath,
            sourceBytes.LongLength,
            cookedBytes.LongLength,
            UpToDate: false,
            Name);
    }
}
