using Aibou.Content.Cooking;
using Aibou.Levels.Streaming;

namespace Aibou.Cooker;

internal sealed class LevelStreamingManifestCooker : IAssetCooker
{
    public string Name => nameof(LevelStreamingManifestCooker);
    public string AssetType => "streaming-manifest";
    public int Version => 1;

    public bool CanCook(string sourcePath) =>
        sourcePath.EndsWith(LevelStreamingManifest.ManifestExtension, StringComparison.OrdinalIgnoreCase);

    public string GetCookedRelativePath(string sourceRelativePath) => sourceRelativePath;

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        LevelStreamingManifest manifest = LevelStreamingManifest.DeserializeJson(sourceBytes);
        if (!(manifest.CellSize > 0f) || !float.IsFinite(manifest.CellSize) ||
            manifest.LoadRadius < 0f || !float.IsFinite(manifest.LoadRadius) ||
            manifest.UnloadRadius < manifest.LoadRadius || !float.IsFinite(manifest.UnloadRadius))
        {
            throw new InvalidDataException("Streaming manifest requires a finite positive CellSize and finite, ordered load/unload radii.");
        }

        var coordinates = new HashSet<LevelCellCoord>();
        var dependencies = new List<AssetCookDependency>();
        LevelCellDescriptor[] cells = manifest.Cells ?? [];
        for (int i = 0; i < cells.Length; i++)
        {
            LevelCellDescriptor cell = cells[i]
                ?? throw new InvalidDataException($"Streaming manifest contains a null cell descriptor at index {i}.");
            if (string.IsNullOrWhiteSpace(cell.LevelUri))
            {
                throw new InvalidDataException($"Streaming manifest cell {cell.Coord.ToKey()} has an empty LevelUri.");
            }

            if (!coordinates.Add(cell.Coord))
            {
                throw new InvalidDataException($"Streaming manifest contains duplicate cell coordinate {cell.Coord.ToKey()}.");
            }

            dependencies.Add(new AssetCookDependency(cell.LevelUri, "level"));
        }

        return dependencies;
    }

    public async ValueTask<AssetCookResult> CookAsync(
        AssetCookContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        _ = GetDependencies(sourceBytes);
        await File.WriteAllBytesAsync(context.OutputPath, sourceBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(
            context.SourceRelativePath,
            context.OutputRelativePath,
            sourceBytes.LongLength,
            sourceBytes.LongLength,
            UpToDate: false,
            Name);
    }
}
