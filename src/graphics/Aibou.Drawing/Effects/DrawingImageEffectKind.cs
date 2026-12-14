namespace Aibou.Drawing;

/// <summary>Supported image effect operations.</summary>
public enum DrawingImageEffectKind
{
    /// <summary>Gaussian blur.</summary>
    GaussianBlur,
    /// <summary>Drop shadow.</summary>
    DropShadow,
    /// <summary>Color matrix transform.</summary>
    ColorMatrix,
    /// <summary>Alpha mask.</summary>
    AlphaMask,
    /// <summary>Luminance mask.</summary>
    LuminanceMask
}
