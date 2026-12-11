using System.Text.Json.Serialization;

namespace Aibou.Content.Materials;

/// <summary>
/// Data transfer object containing texture URI bindings for a <c>.aiboumat.json</c> asset.
/// </summary>
public sealed class MaterialTexturesDto
{
    /// <summary>
    /// Gets or sets the base color texture URI.
    /// </summary>
    [JsonPropertyName("baseColor")]
    public string? BaseColor { get; set; }

    /// <summary>
    /// Gets or sets the tangent-space normal map texture URI.
    /// </summary>
    [JsonPropertyName("normal")]
    public string? Normal { get; set; }

    /// <summary>
    /// Gets or sets the emissive texture URI.
    /// </summary>
    [JsonPropertyName("emissive")]
    public string? Emissive { get; set; }

    /// <summary>
    /// Gets or sets the metallic-roughness texture URI.
    /// </summary>
    [JsonPropertyName("metalRough")]
    public string? MetalRough { get; set; }
}
