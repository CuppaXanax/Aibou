using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Configuration for a rendered frame contact sheet.</summary>
public sealed class VectorContactSheetOptions
{
    /// <summary>Gets the number of thumbnail columns.</summary>
    public int Columns { get; init; } = 4;
    /// <summary>Gets the width of each thumbnail cell.</summary>
    public int CellWidth { get; init; } = 160;
    /// <summary>Gets the height of each thumbnail cell.</summary>
    public int CellHeight { get; init; } = 90;
    /// <summary>Gets the gap between thumbnail cells.</summary>
    public int Spacing { get; init; } = 4;
    /// <summary>Gets the output background color.</summary>
    public DrawingColor Background { get; init; } = DrawingColor.Black;
}
