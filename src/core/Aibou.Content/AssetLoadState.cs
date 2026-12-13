namespace Aibou.Content;

/// <summary>Specifies asset load state values.</summary>
public enum AssetLoadState : byte
{
    /// <summary>The unloaded option.</summary>
    Unloaded = 0,
    /// <summary>The loading option.</summary>
    Loading = 1,
    /// <summary>The loaded option.</summary>
    Loaded = 2,
    /// <summary>The failed option.</summary>
    Failed = 3,
    /// <summary>The evicted option.</summary>
    Evicted = 4
}
