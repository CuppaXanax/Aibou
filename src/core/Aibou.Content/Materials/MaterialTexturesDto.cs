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

    /// <summary>
    /// Gets or sets the toon ramp texture URI.
    /// </summary>
    [JsonPropertyName("ramp")]
    public string? Ramp { get; set; }

    /// <summary>
    /// Gets or sets the illustration lighting map URI.
    /// </summary>
    [JsonPropertyName("ilm")]
    public string? Ilm { get; set; }

    /// <summary>
    /// Gets or sets the face shadow distance field URI.
    /// </summary>
    [JsonPropertyName("sdfFace")]
    public string? SdfFace { get; set; }

    /// <summary>
    /// Gets or sets the custom material texture URI.
    /// </summary>
    [JsonPropertyName("custom0")]
    public string? Custom0 { get; set; }
}
