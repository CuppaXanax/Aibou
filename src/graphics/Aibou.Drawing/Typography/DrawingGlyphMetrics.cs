using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Advance and bounds for one glyph.</summary>
public readonly struct DrawingGlyphMetrics(float advance, Vector2 bearing, DrawingRect bounds)
{
    /// <summary>Gets glyph advance.</summary>
    public readonly float Advance = advance;
    /// <summary>Gets glyph bearing.</summary>
    public readonly Vector2 Bearing = bearing;
    /// <summary>Gets glyph bounds.</summary>
    public readonly DrawingRect Bounds = bounds;
}
