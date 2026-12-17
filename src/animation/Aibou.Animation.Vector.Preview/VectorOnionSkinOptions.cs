using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Configuration for a tinted frame onion-skin PNG.</summary>
public sealed class VectorOnionSkinOptions
{
    /// <summary>Gets the number of earlier frames to include.</summary>
    public int PreviousFrames { get; init; } = 2;
    /// <summary>Gets the number of later frames to include.</summary>
    public int NextFrames { get; init; } = 2;
    /// <summary>Gets the distance in frames between onion exposures.</summary>
    public int FrameStep { get; init; } = 1;
    /// <summary>Gets the tint for earlier frames.</summary>
    public DrawingColor PreviousTint { get; init; } = DrawingColor.Blue;
    /// <summary>Gets the tint for later frames.</summary>
    public DrawingColor NextTint { get; init; } = DrawingColor.Red;
    /// <summary>Gets the opacity applied to each onion exposure.</summary>
    public float Opacity { get; init; } = 0.25f;
    /// <summary>Gets the output background color.</summary>
    public DrawingColor Background { get; init; } = DrawingColor.Transparent;
}
