using System.Numerics;

namespace Aibou.Content.Assets;

/// <summary>
/// Stores the legacy root constants calculated when a material is registered.
/// </summary>
public readonly struct MaterialFallbackParameters
{
    /// <summary>
    /// Gets the base color.
    /// </summary>
    public Vector4 BaseColor { get; init; }

    /// <summary>
    /// Gets the toon shade color.
    /// </summary>
    public Vector4 ShadeColor { get; init; }

    /// <summary>
    /// Gets the toon rim color.
    /// </summary>
    public Vector4 RimColor { get; init; }

    /// <summary>
    /// Gets the packed shading model, metallic, roughness and shade shift.
    /// </summary>
    public Vector4 MaterialParams { get; init; }

    /// <summary>
    /// Gets the toon sharpness and rim power.
    /// </summary>
    public Vector2 MToonParams { get; init; }

    /// <summary>
    /// Gets the alpha cutoff.
    /// </summary>
    public float AlphaCutoff { get; init; }
}
