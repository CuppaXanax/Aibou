namespace Aibou.Drawing;

/// <summary>Shapes Unicode text and reports its measured bounds.</summary>
public interface IDrawingTextShaper
{
    /// <summary>Shapes text into positioned glyphs.</summary>
    DrawingGlyphRun Shape(ReadOnlySpan<char> text, in DrawingTextStyle style);
    /// <summary>Measures text using the requested line width.</summary>
    DrawingTextMetrics Measure(ReadOnlySpan<char> text, in DrawingTextStyle style, float maxWidth = float.PositiveInfinity);
}
