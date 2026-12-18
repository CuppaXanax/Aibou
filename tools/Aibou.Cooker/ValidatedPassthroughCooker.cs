using Aibou.Content.Cooking;

namespace Aibou.Cooker;

internal sealed class ValidatedPassthroughCooker(string name, string assetType, params string[] extensions) : IAssetCooker
{
    public string Name { get; } = name;
    public string AssetType { get; } = assetType;
    public int Version => 1;
    private readonly string[] _extensions = extensions;

    public bool CanCook(string sourcePath) =>
        _extensions.Any(extension => sourcePath.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    public string GetCookedRelativePath(string sourceRelativePath) => sourceRelativePath;

    public IReadOnlyList<AssetCookDependency> GetDependencies(ReadOnlySpan<byte> sourceBytes) => [];

    public async ValueTask<AssetCookResult> CookAsync(AssetCookContext context, CancellationToken cancellationToken = default)
    {
        byte[] sourceBytes = await File.ReadAllBytesAsync(context.SourcePath, cancellationToken).ConfigureAwait(false);
        await AssetValidation.ValidateAsync(context.SourceRelativePath, sourceBytes).ConfigureAwait(false);
        await File.WriteAllBytesAsync(context.OutputPath, sourceBytes, cancellationToken).ConfigureAwait(false);
        return new AssetCookResult(context.SourceRelativePath, context.OutputRelativePath, sourceBytes.LongLength, sourceBytes.LongLength, false, Name);
    }
}
