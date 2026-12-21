namespace Aibou.Drawing;

/// <summary>Font and paint settings supplied to text shaping.</summary>
public readonly struct DrawingTextStyle(IDrawingFontFace fontFace, float fontSize, DrawingColor color)
{
    /// <summary>Gets the selected font face.</summary>
    public readonly IDrawingFontFace FontFace = fontFace;
    /// <summary>Gets font size.</summary>
    public readonly float FontSize = fontSize;
    /// <summary>Gets text color.</summary>
    public readonly DrawingColor Color = color;
    /// <summary>Gets optional OpenType variation coordinates used by capable shapers.</summary>
    /// <remarks>Shapers pass these to optional variable-face contracts; other faces retain their existing behavior.</remarks>
    public DrawingFontVariations Variations { get; init; } = DrawingFontVariations.Empty;
    /// <summary>Gets extra spacing inserted after each character.</summary>
    public float LetterSpacing { get; init; }
    /// <summary>Gets the line advance, or zero to use the face's natural line height.</summary>
    public float LineHeight { get; init; }
    /// <summary>Gets the horizontal alignment applied within the available line width.</summary>
    public DrawingTextAlignment Alignment { get; init; }
    /// <summary>Gets the base paragraph direction used by Unicode-aware shapers.</summary>
    public DrawingTextDirection Direction { get; init; }
    /// <summary>Gets the maximum line width used for wrapping.</summary>
    public float MaxWidth { get; init; } = float.PositiveInfinity;
}
