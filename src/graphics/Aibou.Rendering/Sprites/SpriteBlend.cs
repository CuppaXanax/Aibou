namespace Aibou.Rendering.Sprites;

/// <summary>
/// Specifies the color blending mode used by a <see cref="SpriteBatch"/> flush group.
/// </summary>
public enum SpriteBlend : byte
{
    /// <summary>
    /// Standard straight alpha blending (<c>SrcAlpha</c>, <c>InvSrcAlpha</c>).
    /// </summary>
    AlphaBlend = 0,

    /// <summary>
    /// Premultiplied alpha blending (<c>One</c>, <c>InvSrcAlpha</c>).
    /// </summary>
    PremultipliedAlpha = 1,

    /// <summary>
    /// Additive blending (<c>One</c>, <c>One</c>).
    /// </summary>
    Additive = 2,

    /// <summary>
    /// Opaque blending with no alpha blending.
    /// </summary>
    Opaque = 3
}
