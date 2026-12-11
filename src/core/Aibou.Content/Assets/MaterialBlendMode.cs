namespace Aibou.Content.Assets;

/// <summary>
/// Specifies the color blending mode of a material asset.
/// </summary>
public enum MaterialBlendMode : byte
{
    /// <summary>
    /// Standard opaque rendering without alpha blending.
    /// </summary>
    Opaque = 0,

    /// <summary>
    /// Standard alpha-blended transparency rendered in the forward transparent pass.
    /// </summary>
    AlphaBlend = 1,

    /// <summary>
    /// Additive blending rendered in the forward transparent pass.
    /// </summary>
    Additive = 2
}
