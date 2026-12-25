using System.Text.Json.Serialization;

namespace Aibou.Content.Materials;

/// <summary>Stable shader contract and surface IDs, plus the authored parameter-layout version, used by a material asset.</summary>
public sealed class MaterialAssetSurfaceDto
{
    /// <summary>Gets or sets the canonical contract GUID.</summary>
    [JsonPropertyName("contractId")]
    public string ContractId { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical surface GUID.</summary>
    [JsonPropertyName("surfaceId")]
    public string SurfaceId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets JSON field <c>surface.layoutVersion</c>. Set it to the declared surface layout version when creating
    /// a material; missing legacy values default to version 1 and incompatible versions are rejected at load.
    /// </summary>
    [JsonPropertyName("layoutVersion")]
    public int LayoutVersion { get; set; } = 1;
}
