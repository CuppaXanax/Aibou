using System.Numerics;

namespace Aibou.Rendering.UI;

/// <summary>
/// Provides an embedded 8x8 monospace bitmap font covering printable ASCII characters (32 through 126)
/// packed into a 128x64 RGBA8 atlas texture (16x8 glyph cells).
/// </summary>
public static class BitmapFont8x8
{
    /// <summary>
    /// Gets the pixel width and height of each glyph cell.
    /// </summary>
    public const int GlyphSize = Sprites.SpriteFontAtlas.GlyphSize;

    /// <summary>
    /// Gets the number of glyph columns in the atlas.
    /// </summary>
    public const int Columns = Sprites.SpriteFontAtlas.Columns;

    /// <summary>
    /// Gets the number of glyph rows in the atlas.
    /// </summary>
    public const int Rows = Sprites.SpriteFontAtlas.Rows;

    /// <summary>
    /// Gets the width of the generated RGBA8 font atlas texture in pixels.
    /// </summary>
    public const uint AtlasWidth = Sprites.SpriteFontAtlas.AtlasWidth;

    /// <summary>
    /// Gets the height of the generated RGBA8 font atlas texture in pixels.
    /// </summary>
    public const uint AtlasHeight = Sprites.SpriteFontAtlas.AtlasHeight;

    /// <summary>Builds the RGBA atlas shared with the sprite batch.</summary>
    public static byte[] BuildAtlasRgba() => Sprites.SpriteFontAtlas.BuildAtlasRgba();

    /// <summary>Returns the UV bounds of a printable character.</summary>
    public static void GetGlyphUv(char c, out Vector2 uvMin, out Vector2 uvMax) =>
        Sprites.SpriteFontAtlas.GetGlyphUv(c, out uvMin, out uvMax);
}
