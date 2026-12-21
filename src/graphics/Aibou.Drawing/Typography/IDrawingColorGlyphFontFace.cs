namespace Aibou.Drawing;

/// <summary>Optional per-glyph color classification for a font face.</summary>
public interface IDrawingColorGlyphFontFace : IDrawingFontFace
{
    /// <summary>Determines whether the specified glyph has intrinsic color artwork.</summary>
    bool IsColorGlyph(uint glyphId);
}
