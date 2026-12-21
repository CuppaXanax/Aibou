namespace Aibou.Drawing;

/// <summary>A visual cluster mapped to its original UTF-16 text range.</summary>
public readonly struct DrawingTextCluster(int characterIndex, int characterLength, int lineIndex, float leadingX, float trailingX)
{
    /// <summary>Gets the UTF-16 index of the first code unit in the grapheme cluster.</summary>
    public readonly int CharacterIndex = characterIndex;
    /// <summary>Gets the number of UTF-16 code units in the grapheme cluster.</summary>
    public readonly int CharacterLength = characterLength;
    /// <summary>Gets the zero-based visual line index.</summary>
    public readonly int LineIndex = lineIndex;
    /// <summary>Gets the x coordinate at the logical start of the cluster.</summary>
    public readonly float LeadingX = leadingX;
    /// <summary>Gets the x coordinate at the logical end of the cluster.</summary>
    public readonly float TrailingX = trailingX;
}
