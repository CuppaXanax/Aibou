namespace Aibou.Surfaces;

/// <summary>
/// Specifies how RGB color channels relate to the alpha channel in an <see cref="ISurface"/> RGBA8 pixel buffer.
/// </summary>
public enum SurfaceAlphaMode
{
    /// <summary>
    /// RGB channels are premultiplied by alpha (<c>R' = R * A</c>). Standard for Skia, Avalonia, vector drawing, and Porter-Duff compositing without dark edge fringes.
    /// </summary>
    Premultiplied = 0,

    /// <summary>
    /// RGB channels are stored independently of alpha (unpremultiplied / straight alpha).
    /// </summary>
    Straight = 1,
}
