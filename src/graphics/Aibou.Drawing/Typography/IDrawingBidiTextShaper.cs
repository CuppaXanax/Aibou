namespace Aibou.Drawing;

/// <summary>Marks a shaper that returns glyphs and geometry already arranged in visual bidi order.</summary>
/// <remarks>
/// UI renderers use this capability to avoid reversing a shaped run a second time for right-to-left elements.
/// </remarks>
public interface IDrawingBidiTextShaper : IDrawingTextShaper
{
}
