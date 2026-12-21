using System.Numerics;
using Aibou.Drawing;

namespace Aibou.UI;

/// <summary>Renders a shaped glyph run into an RGBA8 UI surface.</summary>
public interface IUiGlyphRunRasterizer
{
    /// <summary>Rasterizes the positioned glyphs, optionally clipping to a surface-space rectangle.</summary>
    void DrawGlyphRun(
        Span<byte> rgba8,
        int surfaceWidth,
        int surfaceHeight,
        DrawingGlyphRun glyphRun,
        Vector2 origin,
        UiColor color,
        UiRect? clip = null);
}
