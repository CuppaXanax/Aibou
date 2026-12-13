using Aibou.Core.Reload;

namespace Aibou.Content;

/// <summary>Represents a queued GPU upload request for a versioned content asset.</summary>
/// <param name="AssetId">The numeric identifier of the asset slot.</param>
/// <param name="Kind">The category of asset to upload.</param>
/// <param name="Version">The content version of the asset at the time the ticket was enqueued.</param>
public readonly record struct GpuUploadTicket(uint AssetId, AssetKind Kind, uint Version = 1);
