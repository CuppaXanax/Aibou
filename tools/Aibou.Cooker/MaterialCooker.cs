using System.Text.Json;
using Aibou.Content.Cooking;
using Aibou.Content.Materials;

namespace Aibou.Cooker;

internal sealed class MaterialCooker : IAssetCooker
{
    public string Name => nameof(MaterialCooker);
    public string AssetType => "material";
    public int Version => 1;

    public bool CanCook(string sourcePath) =>
        sourcePath.EndsWith(".aiboumat", StringComparison.OrdinalIgnoreCase) ||
        sourcePath.EndsWith(".aiboumat.json", StringComparison.OrdinalIgnoreCase);

    public string GetCookedRelativePath(string sourceRelativePath) =>
        sourceRelativePath.EndsWith(".aiboumat.json", StringComparison.OrdinalIgnoreCase)
            ? sourceRelativePath[..^".json".Length]
            : sourceRelativePath;

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        MaterialAssetDto dto = JsonSerializer.Deserialize(sourceBytes, MaterialJsonContext.Default.MaterialAssetDto)
            ?? throw new InvalidDataException("Material document is empty.");
        return (dto.Textures ?? [])
            .Where(static pair => !string.IsNullOrWhiteSpace(pair.Value))
            .Select(static pair => new AssetCookDependency(pair.Value, "texture"))
            .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
            .ToArray();
    }

    public async ValueTask<AssetCookResult> CookAsync(AssetCookContext context, CancellationToken cancellationToken = default)
    {
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        await AssetValidation.ValidateAsync(context.SourceRelativePath, sourceBytes).ConfigureAwait(false);
        MaterialAssetDto dto = JsonSerializer.Deserialize(sourceBytes, MaterialJsonContext.Default.MaterialAssetDto)
            ?? throw new InvalidDataException($"Material '{context.SourceRelativePath}' is empty.");
        if (dto.Textures is not null)
        {
            foreach (string key in dto.Textures.Keys.ToArray())
            {
                string path = dto.Textures[key];
                if (!string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) && !path.Contains("://", StringComparison.Ordinal))
                {
                    dto.Textures[key] = Path.ChangeExtension(path, ".ktx2").Replace('\\', '/');
                }
            }
        }

        byte[] cookedBytes = JsonSerializer.SerializeToUtf8Bytes(dto, MaterialJsonContext.Default.MaterialAssetDto);
        await File.WriteAllBytesAsync(context.OutputPath, cookedBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, sourceBytes.LongLength, cookedBytes.LongLength, false, Name);
    }
}
