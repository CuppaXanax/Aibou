namespace Aibou.Drawing;

/// <summary>A color and normalized offset in a gradient.</summary>
public readonly struct DrawingGradientStop(float offset, DrawingColor color)
{
    /// <summary>Gets the normalized position.</summary>
    public readonly float Offset = offset;
    /// <summary>Gets the stop color.</summary>
    public readonly DrawingColor Color = color;
}
