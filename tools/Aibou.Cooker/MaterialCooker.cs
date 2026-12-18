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
        await File.WriteAllBytesAsync(context.OutputPath, sourceBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, sourceBytes.LongLength, sourceBytes.LongLength, false, Name);
    }
}
