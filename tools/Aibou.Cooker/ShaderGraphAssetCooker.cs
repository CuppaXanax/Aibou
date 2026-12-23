using System.Text;
using Aibou.Content.Cooking;
using Aibou.Rhi.Shaders.Graph;

namespace Aibou.Cooker;

internal sealed class ShaderGraphAssetCooker : IAssetCooker
{
    public string Name => nameof(ShaderGraphAssetCooker);
    public string AssetType => "shader-graph";
    public int Version => 1;

    public bool CanCook(string sourcePath) =>
        sourcePath.EndsWith(".aibougraph", StringComparison.OrdinalIgnoreCase) ||
        sourcePath.EndsWith(".aibougraph.json", StringComparison.OrdinalIgnoreCase);

    public string GetCookedRelativePath(string sourceRelativePath) =>
        sourceRelativePath.EndsWith(".aibougraph.json", StringComparison.OrdinalIgnoreCase)
            ? sourceRelativePath[..^".json".Length]
            : sourceRelativePath;

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes)
    {
        ShaderGraphAsset asset = ShaderGraphAssetCodec.Deserialize(Encoding.UTF8.GetString(sourceBytes));
        return asset.Dependencies
            .Where(static dependency => dependency.ParameterName is not null)
            .Select(static dependency => new AssetCookDependency(dependency.LogicalPath, "texture"))
            .OrderBy(static dependency => dependency.Path, StringComparer.Ordinal)
            .ToArray();
    }

    public async ValueTask<AssetCookResult> CookAsync(
        AssetCookContext context,
        CancellationToken cancellationToken = default)
    {
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        ShaderGraphAsset asset = ShaderGraphAssetCodec.Deserialize(Encoding.UTF8.GetString(sourceBytes));
        ShaderGraphAsset packagedAsset = ShaderGraphAsset.Create(
            asset.AssetId,
            asset.Graph,
            asset.Dependencies,
            asset.LogicalPath ?? context.SourceRelativePath);
        byte[] cookedBytes = Encoding.UTF8.GetBytes(ShaderGraphAssetCodec.Serialize(packagedAsset));
        await File.WriteAllBytesAsync(context.OutputPath, cookedBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(
            context.SourceRelativePath,
            context.OutputRelativePath,
            sourceBytes.LongLength,
            cookedBytes.LongLength,
            false,
            Name);
    }
}
