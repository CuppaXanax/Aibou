namespace Aibou.Drawing;

/// <summary>Base direction used when laying out a text paragraph.</summary>
public enum DrawingTextDirection
{
    /// <summary>Resolve the direction from the first strong Unicode character.</summary>
    Auto,
    /// <summary>Lay out the paragraph with a left-to-right base direction.</summary>
    LeftToRight,
    /// <summary>Lay out the paragraph with a right-to-left base direction.</summary>
    RightToLeft
}
