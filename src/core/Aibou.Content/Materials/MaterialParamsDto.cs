using System.Text.Json.Serialization;

namespace Aibou.Content.Materials;

/// <summary>
/// Data transfer object containing built-in scalar and color material parameters for a <c>.aiboumat.json</c> asset.
/// </summary>
public sealed class MaterialParamsDto
{
    /// <summary>
    /// Gets or sets the RGBA base color factor (length 4).
    /// </summary>
    [JsonPropertyName("baseColor")]
    public float[]? BaseColor { get; set; }

    /// <summary>
    /// Gets or sets the metallic factor in <c>[0, 1]</c>.
    /// </summary>
    [JsonPropertyName("metallic")]
    public float? Metallic { get; set; }

    /// <summary>
    /// Gets or sets the roughness factor in <c>[0, 1]</c>.
    /// </summary>
    [JsonPropertyName("roughness")]
    public float? Roughness { get; set; }

    /// <summary>
    /// Gets or sets the tangent-space normal map scale.
    /// </summary>
    [JsonPropertyName("normalScale")]
    public float? NormalScale { get; set; }

    /// <summary>
    /// Gets or sets the ambient occlusion strength.
    /// </summary>
    [JsonPropertyName("occlusionStrength")]
    public float? OcclusionStrength { get; set; }

    /// <summary>
    /// Gets or sets the RGB emissive color factor (length 3).
    /// </summary>
    [JsonPropertyName("emissive")]
    public float[]? Emissive { get; set; }

    /// <summary>
    /// Gets or sets the scalar multiplier applied to <see cref="Emissive"/>.
    /// </summary>
    [JsonPropertyName("emissiveStrength")]
    public float? EmissiveStrength { get; set; }

    /// <summary>
    /// Gets or sets the MToon shade color (RGB length 3 or RGBA length 4).
    /// </summary>
    [JsonPropertyName("shadeColor")]
    public float[]? ShadeColor { get; set; }

    /// <summary>
    /// Gets or sets the MToon shading shift threshold.
    /// </summary>
    [JsonPropertyName("shadeShift")]
    public float? ShadeShift { get; set; }

    /// <summary>
    /// Gets or sets the MToon toony ramp sharpness.
    /// </summary>
    [JsonPropertyName("toony")]
    public float? Toony { get; set; }

    /// <summary>
    /// Gets or sets the MToon rim color (RGB length 3).
    /// </summary>
    [JsonPropertyName("rimColor")]
    public float[]? RimColor { get; set; }

    /// <summary>
    /// Gets or sets the MToon rim Fresnel exponent.
    /// </summary>
    [JsonPropertyName("rimPower")]
    public float? RimPower { get; set; }

    /// <summary>
    /// Gets or sets the MToon outline width.
    /// </summary>
    [JsonPropertyName("outlineWidth")]
    public float? OutlineWidth { get; set; }
}
