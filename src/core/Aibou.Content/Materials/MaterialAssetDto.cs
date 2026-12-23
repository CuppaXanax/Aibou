using System.Text.Json.Serialization;
using Aibou.Content.Assets;

namespace Aibou.Content.Materials;

/// <summary>
/// Data transfer object representing a version 1 <c>.aiboumat.json</c> material asset file.
/// </summary>
public sealed class MaterialAssetDto
{
    /// <summary>
    /// Gets or sets the schema version of the material file. Must be <c>1</c>.
    /// </summary>
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    /// <summary>
    /// Gets or sets the optional display name of the material.
    /// </summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the shader template identifier (for example <c>Aibou/Standard</c>, <c>Aibou/MToon</c>, or <c>Aibou/Unlit</c>).
    /// </summary>
    [JsonPropertyName("template")]
    public string? Template { get; set; }

    /// <summary>Gets or sets the stable generated shader surface identity.</summary>
    [JsonPropertyName("surface")]
    public MaterialAssetSurfaceDto? Surface { get; set; }

    /// <summary>
    /// Gets or sets the material blend mode.
    /// </summary>
    [JsonPropertyName("blend")]
    public MaterialBlendMode Blend { get; set; } = MaterialBlendMode.Opaque;

    /// <summary>
    /// Gets or sets the optional triangle cull mode override.
    /// </summary>
    [JsonPropertyName("cull")]
    public MaterialCullMode? Cull { get; set; }

    /// <summary>
    /// Gets or sets the alpha cutout threshold in the range <c>[0, 1]</c>.
    /// </summary>
    [JsonPropertyName("alphaCutoff")]
    public float AlphaCutoff { get; set; }

    /// <summary>
    /// Gets or sets the explicit shader feature flags requested by this material.
    /// </summary>
    [JsonPropertyName("features")]
    public string[]? Features { get; set; }

    /// <summary>
    /// Gets or sets the typed material parameter values.
    /// </summary>
    [JsonPropertyName("params")]
    public MaterialParamsDto? Params { get; set; }

    /// <summary>
    /// Gets or sets named scalar shader parameters.
    /// </summary>
    [JsonPropertyName("scalars")]
    public Dictionary<string, float>? Scalars { get; set; }

    /// <summary>
    /// Gets or sets named vector shader parameters (four components each).
    /// </summary>
    [JsonPropertyName("vectors")]
    public Dictionary<string, float[]>? Vectors { get; set; }

    /// <summary>
    /// Gets or sets the relative or absolute texture URIs bound by this material.
    /// </summary>
    [JsonPropertyName("textures")]
    public Dictionary<string, string>? Textures { get; set; }

    /// <summary>
    /// Gets or sets optional custom scalar parameters keyed by parameter name.
    /// </summary>
    [JsonPropertyName("custom")]
    public Dictionary<string, float>? Custom { get; set; }
}
