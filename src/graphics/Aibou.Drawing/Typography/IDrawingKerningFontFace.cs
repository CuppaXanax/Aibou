namespace Aibou.Drawing;

/// <summary>Optional kerning capability for font faces.</summary>
public interface IDrawingKerningFontFace
{
    /// <summary>Gets the scaled horizontal adjustment between two adjacent glyphs.</summary>
    float GetKerning(uint leftGlyphId, uint rightGlyphId, float fontSize);
}
