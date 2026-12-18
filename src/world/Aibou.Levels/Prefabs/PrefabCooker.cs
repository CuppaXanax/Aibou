using Aibou.Content.Cooking;

namespace Aibou.Levels.Prefabs;

/// <summary>
/// Cooks diffable JSON authoring prefab documents (<c>.aibouprefab.json</c>) into compact binary MemoryPack runtime prefabs (<c>.aibouprefab</c>).
/// </summary>
public sealed class PrefabCooker : IAssetCooker
{
    /// <summary>
    /// The canonical file extension for diffable JSON authoring prefab documents.
    /// </summary>
    public const string AuthoringExtension = ".aibouprefab.json";

    /// <summary>
    /// The canonical file extension for cooked binary MemoryPack runtime prefab documents.
    /// </summary>
    public const string CookedExtension = ".aibouprefab";

    /// <inheritdoc />
    public string Name => nameof(PrefabCooker);

    /// <inheritdoc />
    public string AssetType => "prefab";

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
    /// Cooks UTF-8 JSON authoring prefab bytes directly into cooked binary MemoryPack <c>.aibouprefab</c> bytes in memory.
    /// </summary>
    /// <param name="utf8Json">The UTF-8 encoded <c>.aibouprefab.json</c> bytes.</param>
    /// <returns>The cooked binary MemoryPack <c>.aibouprefab</c> bytes.</returns>
    public static byte[] CookBytes(ReadOnlySpan<byte> utf8Json)
    {
        PrefabDocument document = PrefabSerializer.DeserializeJson(utf8Json);
        if (document.Version != 1)
        {
            throw new InvalidDataException($"Unsupported prefab document schema version {document.Version}; expected version 1.");
        }

        return PrefabSerializer.Serialize(document);
    }

    /// <inheritdoc />
    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        PrefabDocument document = PrefabSerializer.DeserializeJson(sourceBytes);
        var dependencies = new List<AssetCookDependency>();
        if (!string.IsNullOrWhiteSpace(document.BasePrefabUri))
        {
            dependencies.Add(new AssetCookDependency(document.BasePrefabUri, "prefab"));
        }

        foreach (LevelEntityDesc entity in document.Entities)
        {
            if (!string.IsNullOrWhiteSpace(entity.Model))
            {
                dependencies.Add(new AssetCookDependency(entity.Model, "model"));
            }
        }

        if (document.Overrides is not null)
        {
            foreach (PrefabPropertyOverride propertyOverride in document.Overrides)
            {
                if (!string.IsNullOrWhiteSpace(propertyOverride.Model))
                {
                    dependencies.Add(new AssetCookDependency(propertyOverride.Model, "model"));
                }
            }
        }

        return dependencies.OrderBy(static dependency => dependency.Path, StringComparer.Ordinal).ToArray();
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
