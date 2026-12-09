namespace Aibou.Content;

public enum AssetLoadState : byte
{
    Unloaded = 0,
    Loading = 1,
    Loaded = 2,
    Failed = 3,
    Evicted = 4
}
