using System.Numerics;

namespace Aibou.Drawing;

/// <summary>A glyph identifier and its positioned metrics.</summary>
public readonly struct DrawingPositionedGlyph(uint glyphId, Vector2 position, DrawingGlyphMetrics metrics)
{
    /// <summary>Gets the glyph identifier.</summary>
    public readonly uint GlyphId = glyphId;
    /// <summary>Gets glyph position.</summary>
    public readonly Vector2 Position = position;
    /// <summary>Gets glyph metrics.</summary>
    public readonly DrawingGlyphMetrics Metrics = metrics;
}
