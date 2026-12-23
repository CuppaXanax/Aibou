using System.Text.Json.Serialization;

namespace Aibou.Content.Materials;

/// <summary>Stable shader contract and surface IDs used by a material asset.</summary>
public sealed class MaterialAssetSurfaceDto
{
    /// <summary>Gets or sets the canonical contract GUID.</summary>
    [JsonPropertyName("contractId")]
    public string ContractId { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical surface GUID.</summary>
    [JsonPropertyName("surfaceId")]
    public string SurfaceId { get; set; } = string.Empty;
}
