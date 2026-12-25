using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>
/// Describes a material's identity, render state, and named shader parameters.
/// </summary>
public sealed class AibouMaterial
{
    /// <summary>
    /// Gets the material name.
    /// </summary>
    public string Name { get; init; } = string.Empty;
    /// <summary>
    /// Gets the shading model.
    /// </summary>
    public MaterialShadingModel ShadingModel { get; init; } = MaterialShadingModel.PbrMetallicRoughness;
    /// <summary>
    /// Gets the optional shader template name.
    /// </summary>
    public string? ShaderTemplate { get; init; }
    /// <summary>Gets the optional stable shader surface contract ID.</summary>
    public Guid? ShaderSurfaceContractId { get; init; }
    /// <summary>Gets the optional stable shader surface ID.</summary>
    public Guid? ShaderSurfaceId { get; init; }
    /// <summary>
    /// Gets or sets the shader surface parameter-layout version authored by this material. Set it to the declared
    /// surface layout version when creating a surface-backed material (for example,
    /// <c>new AibouMaterial { ShaderSurfaceLayoutVersion = 2 }</c>); legacy materials default to version 1.
    /// </summary>
    public int ShaderSurfaceLayoutVersion { get; set; } = 1;
    /// <summary>
    /// Gets the blend mode.
    /// </summary>
    public MaterialBlendMode BlendMode { get; init; } = MaterialBlendMode.Opaque;
    /// <summary>
    /// Gets the optional cull mode.
    /// </summary>
    public MaterialCullMode? CullMode { get; init; }
    /// <summary>
    /// Gets whether both sides are rendered.
    /// </summary>
    public bool DoubleSided { get; init; }
    /// <summary>
    /// Gets the alpha test threshold.
    /// </summary>
    public float AlphaCutoff { get; init; }
    /// <summary>
    /// Gets optional shader feature overrides.
    /// </summary>
    public string[]? FeatureOverrides { get; init; }
    /// <summary>
    /// Gets the named scalar parameters. The reserved names <c>custom0</c> through <c>custom3</c> supply the X component
    /// of the corresponding custom Float4 row.
    /// </summary>
    public Dictionary<string, float> Scalars { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Gets the named vector parameters. The reserved names <c>custom0</c> through <c>custom3</c> supply the complete
    /// corresponding custom Float4 row and take precedence over a scalar value with the same name for that row.
    /// </summary>
    public Dictionary<string, Vector4> Vectors { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Gets the named texture handles.
    /// </summary>
    public Dictionary<string, AssetHandle<AibouTexture>> Textures { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a scalar parameter or a fallback value.
    /// </summary>
    /// <param name="name">Parameter name.</param>
    /// <param name="defaultValue">Value returned when absent.</param>
    /// <returns>The parameter value.</returns>
    public float GetScalar(string name, float defaultValue = 0f) =>
        Scalars.TryGetValue(name, out float value) ? value : defaultValue;

    /// <summary>
    /// Gets a vector parameter or a fallback value.
    /// </summary>
    /// <param name="name">Parameter name.</param>
    /// <param name="defaultValue">Value returned when absent.</param>
    /// <returns>The parameter value.</returns>
    public Vector4 GetVector(string name, Vector4 defaultValue = default) =>
        Vectors.TryGetValue(name, out Vector4 value) ? value : defaultValue;

    /// <summary>
    /// Gets a texture handle, or an invalid handle when absent.
    /// </summary>
    /// <param name="name">Parameter name.</param>
    /// <returns>The texture handle.</returns>
    public AssetHandle<AibouTexture> GetTexture(string name) =>
        Textures.TryGetValue(name, out var value) ? value : AssetHandle<AibouTexture>.Invalid;

    /// <summary>
    /// Sets a named scalar parameter.
    /// </summary>
    /// <param name="name">Parameter name.</param>
    /// <param name="value">Parameter value.</param>
    public void SetScalar(string name, float value) => Scalars[name] = value;

    /// <summary>
    /// Sets a named vector parameter.
    /// </summary>
    /// <param name="name">Parameter name.</param>
    /// <param name="value">Parameter value.</param>
    public void SetVector(string name, Vector4 value) => Vectors[name] = value;

    /// <summary>
    /// Sets a named texture handle.
    /// </summary>
    /// <param name="name">Parameter name.</param>
    /// <param name="value">Texture handle.</param>
    public void SetTexture(string name, AssetHandle<AibouTexture> value) => Textures[name] = value;
}
