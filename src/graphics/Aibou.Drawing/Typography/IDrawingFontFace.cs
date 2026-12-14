namespace Aibou.Drawing;

/// <summary>Font face identity used by shaped glyph runs.</summary>
public interface IDrawingFontFace
{
    /// <summary>Gets the family name.</summary>
    string FamilyName { get; }
    /// <summary>Gets the number of font units per em.</summary>
    float UnitsPerEm { get; }
    /// <summary>Gets the ascent in font units.</summary>
    float Ascent { get; }
    /// <summary>Gets the descent in font units.</summary>
    float Descent { get; }
    /// <summary>Gets the line gap in font units.</summary>
    float LineGap { get; }
    /// <summary>Looks up the glyph corresponding to a Unicode code point.</summary>
    bool TryGetGlyphId(int codePoint, out uint glyphId);
    /// <summary>Gets scaled metrics for a glyph.</summary>
    DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize);
    /// <summary>Appends a glyph outline to a path builder.</summary>
    bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder);
}
