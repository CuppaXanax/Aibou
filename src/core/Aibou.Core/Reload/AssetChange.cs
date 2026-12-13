namespace Aibou.Core.Reload;

/// <summary>
/// Describes a hot-reload change or inbound reload payload for an engine asset.
/// </summary>
/// <param name="Kind">The category of asset that changed.</param>
/// <param name="AssetId">The stable numeric identifier of the asset slot, or zero when resolved by URI.</param>
/// <param name="Version">The monotonically incremented content version of the asset.</param>
/// <param name="Uri">The optional logical asset URI associated with the change.</param>
/// <param name="Payload">Optional raw asset bytes pushed directly from a remote source.</param>
public readonly record struct AssetChange(
    AssetKind Kind,
    uint AssetId,
    uint Version,
    string? Uri = null,
    ReadOnlyMemory<byte>? Payload = null);
