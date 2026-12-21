namespace Aibou.Drawing;

/// <summary>Optional variation-aware glyph metrics and outline operations.</summary>
public interface IDrawingVariableFontFace : IDrawingFontFace
{
    /// <summary>Gets metrics for a glyph at the specified immutable variation coordinates.</summary>
    DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize, DrawingFontVariations variations);
    /// <summary>Appends a glyph outline at the specified immutable variation coordinates.</summary>
    bool TryGetGlyphOutline(
        uint glyphId,
        float fontSize,
        DrawingFontVariations variations,
        DrawingPathBuilder builder);
}
