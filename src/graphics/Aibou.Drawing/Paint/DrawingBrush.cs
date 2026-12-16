using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Immutable paint source for drawing operations.</summary>
public sealed class DrawingBrush
{
    private DrawingBrush(DrawingBrushKind kind, DrawingColor color, Vector2 start, Vector2 end, float radius, DrawingGradientStop[]? stops, IDrawingImage? image, Matrix3x2 transform, float opacity, DrawingExtendMode extendMode)
    {
        Kind = kind;
        Color = color;
        Start = start;
        End = end;
        Radius = radius;
        Stops = stops ?? [];
        ImageSource = image;
        Transform = transform;
        Opacity = opacity;
        ExtendMode = extendMode;
    }
    /// <summary>Gets the paint kind.</summary>
    public DrawingBrushKind Kind { get; }
    /// <summary>Gets the solid color.</summary>
    public DrawingColor Color { get; }
    /// <summary>Gets the first gradient point.</summary>
    public Vector2 Start { get; }
    /// <summary>Gets the second gradient point or radial center.</summary>
    public Vector2 End { get; }
    /// <summary>Gets the radial gradient radius.</summary>
    public float Radius { get; }
    /// <summary>Gets the gradient stops.</summary>
    public ReadOnlyMemory<DrawingGradientStop> Stops { get; }
    /// <summary>Gets the image source, if any.</summary>
    public IDrawingImage? ImageSource { get; }
    /// <summary>Gets the brush-space transform.</summary>
    public Matrix3x2 Transform { get; }
    /// <summary>Gets brush opacity.</summary>
    public float Opacity { get; }
    /// <summary>Gets gradient extension behavior.</summary>
    public DrawingExtendMode ExtendMode { get; }
    /// <summary>Creates a solid brush.</summary>
    public static DrawingBrush Solid(DrawingColor color, float opacity = 1) => new(DrawingBrushKind.Solid, color, default, default, 0, null, null, Matrix3x2.Identity, opacity, DrawingExtendMode.Clamp);
    /// <summary>Creates a linear gradient brush.</summary>
    public static DrawingBrush LinearGradient(Vector2 start, Vector2 end, ReadOnlySpan<DrawingGradientStop> stops, DrawingExtendMode extendMode = DrawingExtendMode.Clamp, Matrix3x2 transform = default, float opacity = 1) =>
        new(DrawingBrushKind.LinearGradient, default, start, end, 0, stops.ToArray(), null, transform == default ? Matrix3x2.Identity : transform, opacity, extendMode);
    /// <summary>Creates a radial gradient brush.</summary>
    public static DrawingBrush RadialGradient(Vector2 center, float radius, ReadOnlySpan<DrawingGradientStop> stops, DrawingExtendMode extendMode = DrawingExtendMode.Clamp, Matrix3x2 transform = default, float opacity = 1) =>
        new(DrawingBrushKind.RadialGradient, default, center, center, radius, stops.ToArray(), null, transform == default ? Matrix3x2.Identity : transform, opacity, extendMode);
    /// <summary>Creates an image brush.</summary>
    public static DrawingBrush Image(IDrawingImage image, Matrix3x2 transform, float opacity = 1) =>
        new(DrawingBrushKind.Image, default, default, default, 0, null, image ?? throw new ArgumentNullException(nameof(image)), transform, opacity, DrawingExtendMode.Clamp);
    /// <summary>Creates an image brush with an explicit extension mode.</summary>
    public static DrawingBrush Image(IDrawingImage image, Matrix3x2 transform, DrawingExtendMode extendMode, float opacity = 1) =>
        new(DrawingBrushKind.Image, default, default, default, 0, null, image ?? throw new ArgumentNullException(nameof(image)), transform, opacity, extendMode);
}
