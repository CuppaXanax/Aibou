namespace Aibou.Drawing;

/// <summary>Options used when pushing an isolated drawing layer.</summary>
public readonly struct DrawingLayerDesc(float opacity = 1, DrawingBlendMode blendMode = DrawingBlendMode.SourceOver, IDrawingImage? mask = null, DrawingMaskMode maskMode = DrawingMaskMode.Alpha, DrawingImageEffect? effect = null)
{
    /// <summary>Gets layer opacity.</summary>
    public readonly float Opacity = opacity;
    /// <summary>Gets the layer blend operation.</summary>
    public readonly DrawingBlendMode BlendMode = blendMode;
    /// <summary>Gets the optional layer mask.</summary>
    public readonly IDrawingImage? Mask = mask;
    /// <summary>Gets the mask interpretation.</summary>
    public readonly DrawingMaskMode MaskMode = maskMode;
    /// <summary>Gets the optional image effect.</summary>
    public readonly DrawingImageEffect? Effect = effect;
}
