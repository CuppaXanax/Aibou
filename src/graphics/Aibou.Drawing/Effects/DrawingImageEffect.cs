using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Describes a post-processing effect attached to a drawing layer.</summary>
public sealed record DrawingImageEffect
{
    private DrawingImageEffect(DrawingImageEffectKind kind, float radius, DrawingColor color, Vector2 offset, DrawingColorMatrix matrix, IDrawingImage? mask)
    {
        Kind = kind;
        Radius = radius;
        Color = color;
        Offset = offset;
        Matrix = matrix;
        Mask = mask;
    }
    /// <summary>Gets the effect kind.</summary>
    public DrawingImageEffectKind Kind { get; }
    /// <summary>Gets blur or shadow radius.</summary>
    public float Radius { get; }
    /// <summary>Gets shadow color.</summary>
    public DrawingColor Color { get; }
    /// <summary>Gets shadow offset.</summary>
    public System.Numerics.Vector2 Offset { get; }
    /// <summary>Gets the color matrix.</summary>
    public DrawingColorMatrix Matrix { get; }
    /// <summary>Gets optional mask image.</summary>
    public IDrawingImage? Mask { get; }
    /// <summary>Creates a Gaussian blur effect.</summary>
    public static DrawingImageEffect GaussianBlur(float radius) => new(DrawingImageEffectKind.GaussianBlur, radius, default, default, default, null);
    /// <summary>Creates a drop shadow effect.</summary>
    public static DrawingImageEffect DropShadow(float radius, System.Numerics.Vector2 offset, DrawingColor color) => new(DrawingImageEffectKind.DropShadow, radius, color, offset, default, null);
    /// <summary>Creates a color matrix effect.</summary>
    public static DrawingImageEffect ColorMatrix(DrawingColorMatrix matrix) => new(DrawingImageEffectKind.ColorMatrix, 0, default, default, matrix, null);
    /// <summary>Creates an alpha mask effect.</summary>
    public static DrawingImageEffect AlphaMask(IDrawingImage image) => new(DrawingImageEffectKind.AlphaMask, 0, default, default, default, image);
    /// <summary>Creates a luminance mask effect.</summary>
    public static DrawingImageEffect LuminanceMask(IDrawingImage image) => new(DrawingImageEffectKind.LuminanceMask, 0, default, default, default, image);
}
