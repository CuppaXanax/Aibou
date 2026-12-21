namespace Aibou.Drawing;

/// <summary>A line's UTF-16 range and caret geometry in a glyph run.</summary>
public readonly struct DrawingTextLine(int characterIndex, int characterLength, float leadingX, float trailingX, float top, float height)
{
    /// <summary>Gets the UTF-16 index at the start of the line.</summary>
    public readonly int CharacterIndex = characterIndex;
    /// <summary>Gets the number of UTF-16 code units covered by the line.</summary>
    public readonly int CharacterLength = characterLength;
    /// <summary>Gets the x coordinate at the logical start of the line.</summary>
    public readonly float LeadingX = leadingX;
    /// <summary>Gets the x coordinate at the logical end of the line.</summary>
    public readonly float TrailingX = trailingX;
    /// <summary>Gets the top of the line's caret and selection area.</summary>
    public readonly float Top = top;
    /// <summary>Gets the height of the line's caret and selection area.</summary>
    public readonly float Height = height;
}
