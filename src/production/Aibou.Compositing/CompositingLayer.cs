using System.Numerics;

namespace Aibou.Compositing;

/// <summary>Describes a premultiplied linear image, optional mask/key and source-to-output transform.</summary>
public readonly struct CompositingLayer
{
    /// <summary>Creates a composition layer.</summary>
    public CompositingLayer(
        int width,
        int height,
        ReadOnlyMemory<LinearRgba> pixels,
        Matrix3x2 transform,
        float opacity = 1,
        ReadOnlyMemory<LinearRgba> mask = default,
        int maskWidth = 0,
        int maskHeight = 0,
        MaskChannel maskChannel = MaskChannel.Alpha,
        ColorKey? colorKey = null,
        CompositingBlendMode blendMode = CompositingBlendMode.SourceOver)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (pixels.Length < checked(width * height))
        {
            throw new ArgumentException("Layer pixels do not cover the declared dimensions.", nameof(pixels));
        }

        if (!float.IsFinite(opacity) || opacity is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(opacity));
        }

        if (!float.IsFinite(transform.M11) || !float.IsFinite(transform.M12)
            || !float.IsFinite(transform.M21) || !float.IsFinite(transform.M22)
            || !float.IsFinite(transform.M31) || !float.IsFinite(transform.M32))
        {
            throw new ArgumentException("Transform components must be finite.", nameof(transform));
        }

        if (mask.IsEmpty)
        {
            if (maskWidth != 0 || maskHeight != 0)
            {
                throw new ArgumentException("Mask dimensions must be zero when there is no mask.", nameof(mask));
            }
        }
        else
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maskWidth);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maskHeight);
            if (mask.Length < checked(maskWidth * maskHeight))
            {
                throw new ArgumentException("Mask values do not cover the declared dimensions.", nameof(mask));
            }
        }

        if (!Enum.IsDefined(maskChannel))
        {
            throw new ArgumentOutOfRangeException(nameof(maskChannel));
        }

        if (!Enum.IsDefined(blendMode))
        {
            throw new ArgumentOutOfRangeException(nameof(blendMode));
        }

        if (colorKey is ColorKey key && (!float.IsFinite(key.R) || !float.IsFinite(key.G)
            || !float.IsFinite(key.B) || !float.IsFinite(key.Tolerance) || key.Tolerance < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(colorKey));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
        Transform = transform;
        Opacity = opacity;
        Mask = mask;
        MaskWidth = maskWidth;
        MaskHeight = maskHeight;
        MaskChannel = maskChannel;
        ColorKey = colorKey;
        BlendMode = blendMode;
    }

    /// <summary>Layer pixel width.</summary>
    public int Width { get; }
    /// <summary>Layer pixel height.</summary>
    public int Height { get; }
    /// <summary>Linear premultiplied source pixels.</summary>
    public ReadOnlyMemory<LinearRgba> Pixels { get; }
    /// <summary>Maps source coordinates into output coordinates.</summary>
    public Matrix3x2 Transform { get; }
    /// <summary>Layer opacity.</summary>
    public float Opacity { get; }
    /// <summary>Optional normalized mask values.</summary>
    public ReadOnlyMemory<LinearRgba> Mask { get; }
    /// <summary>Mask width, or zero when no mask is supplied.</summary>
    public int MaskWidth { get; }
    /// <summary>Mask height, or zero when no mask is supplied.</summary>
    public int MaskHeight { get; }
    /// <summary>Mask channel interpretation.</summary>
    public MaskChannel MaskChannel { get; }
    /// <summary>Optional linear straight-RGB chroma key.</summary>
    public ColorKey? ColorKey { get; }
    /// <summary>Blend operation applied to the filtered layer.</summary>
    public CompositingBlendMode BlendMode { get; }

    internal bool TryGetInverse(out Matrix3x2 inverse) => Matrix3x2.Invert(Transform, out inverse);
}
