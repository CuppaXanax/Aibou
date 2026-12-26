namespace Aibou.Content;

internal sealed class AssetSlot<T>
{
    internal T Asset;
    internal readonly uint Generation;
    internal uint Version;
    internal long LastReloadSequence;
    internal string? Uri;
    internal bool Generated;

    internal AssetSlot(T asset, uint generation = 1, uint version = 1, string? uri = null)
    {
        Asset = asset;
        Generation = generation;
        Version = version;
        Uri = uri;
    }
}
