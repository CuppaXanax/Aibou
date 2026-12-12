namespace Aibou.Rendering.Materials;

/// <summary>
/// Identifies a built-in texture binding slot on a <see cref="MaterialInstance"/>.
/// </summary>
public enum MaterialTextureSlot : byte
{
    /// <summary>
    /// Base color (albedo) texture slot.
    /// </summary>
    BaseColor = 0,

    /// <summary>
    /// Tangent-space normal map texture slot.
    /// </summary>
    Normal = 1,

    /// <summary>
    /// Emissive radiance texture slot.
    /// </summary>
    Emissive = 2,

    /// <summary>
    /// Metallic-roughness packed texture slot (G = roughness, B = metallic).
    /// </summary>
    MetalRough = 3,

    /// <summary>
    /// The toon color ramp lookup texture.
    /// </summary>
    Ramp = 4,

    /// <summary>
    /// The packed illustration lighting map.
    /// </summary>
    Ilm = 5,

    /// <summary>
    /// The signed-distance face shadow texture.
    /// </summary>
    SdfFace = 6,

    /// <summary>
    /// The user-defined material texture.
    /// </summary>
    Custom0 = 7
}
