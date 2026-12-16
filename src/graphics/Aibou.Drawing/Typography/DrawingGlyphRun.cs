namespace Aibou.Drawing;

/// <summary>Glyphs shaped for a font face and size.</summary>
public sealed class DrawingGlyphRun
{
    private readonly DrawingPositionedGlyph[] _glyphs;
    /// <summary>Creates a positioned glyph run.</summary>
    public DrawingGlyphRun(IDrawingFontFace fontFace, float fontSize, ReadOnlySpan<DrawingPositionedGlyph> glyphs)
    {
        FontFace = fontFace ?? throw new ArgumentNullException(nameof(fontFace));
        FontSize = fontSize;
        _glyphs = glyphs.ToArray();
    }
    /// <summary>Gets the font face.</summary>
    public IDrawingFontFace FontFace { get; }
    /// <summary>Gets the font size.</summary>
    public float FontSize { get; }
    /// <summary>Gets positioned glyphs.</summary>
    public ReadOnlyMemory<DrawingPositionedGlyph> Glyphs => _glyphs;
}
