using System.Numerics;

namespace Aibou.Compositing;

/// <summary>Allocation-free CPU compositor for linear premultiplied layer data.</summary>
public static class LinearCompositor
{
    /// <summary>Composites layers in authored order into the caller-owned output span.</summary>
    public static void Compose(ReadOnlySpan<CompositingLayer> layers, Span<LinearRgba> destination, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int pixelCount = checked(width * height);
        if (destination.Length < pixelCount)
        {
            throw new ArgumentException("Destination span is smaller than the requested output.", nameof(destination));
        }

        for (int i = 0; i < layers.Length; i++)
        {
            if (!layers[i].TryGetInverse(out _))
            {
                throw new ArgumentException($"Layer {i} has a singular transform.", nameof(layers));
            }
        }

        Span<LinearRgba> output = destination[..pixelCount];
        output.Clear();
        for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
        {
            CompositingLayer layer = layers[layerIndex];
            _ = layer.TryGetInverse(out Matrix3x2 inverse);
            ReadOnlySpan<LinearRgba> source = layer.Pixels.Span;
            ReadOnlySpan<LinearRgba> mask = layer.Mask.Span;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Vector2 sourcePoint = Vector2.Transform(new Vector2(x + .5f, y + .5f), inverse);
                    int sourceX = (int)MathF.Floor(sourcePoint.X);
                    int sourceY = (int)MathF.Floor(sourcePoint.Y);
                    if ((uint)sourceX >= (uint)layer.Width || (uint)sourceY >= (uint)layer.Height)
                    {
                        continue;
                    }

                    int sourceIndex = sourceY * layer.Width + sourceX;
                    LinearRgba pixel = source[sourceIndex];
                    float factor = layer.Opacity;
                    if (layer.ColorKey is ColorKey key && IsKey(pixel, key))
                    {
                        continue;
                    }

                    if (!mask.IsEmpty)
                    {
                        int maskX = Math.Min((int)((long)sourceX * layer.MaskWidth / layer.Width), layer.MaskWidth - 1);
                        int maskY = Math.Min((int)((long)sourceY * layer.MaskHeight / layer.Height), layer.MaskHeight - 1);
                        LinearRgba maskPixel = mask[maskY * layer.MaskWidth + maskX];
                        float value = layer.MaskChannel == MaskChannel.Alpha
                            ? maskPixel.A
                            : Math.Clamp(maskPixel.R * .2126f + maskPixel.G * .7152f + maskPixel.B * .0722f, 0, 1);
                        factor *= value;
                    }

                    if (factor <= 0)
                    {
                        continue;
                    }

                    int destinationIndex = y * width + x;
                    output[destinationIndex] = LinearRgba.Over(pixel.Scale(factor), output[destinationIndex]);
                }
            }
        }
    }

    /// <summary>Allocates and returns a new composed image.</summary>
    public static LinearRgba[] Compose(ReadOnlySpan<CompositingLayer> layers, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        LinearRgba[] output = new LinearRgba[checked(width * height)];
        Compose(layers, output, width, height);
        return output;
    }

    internal static LinearRgba ApplyLayerFilters(CompositingLayer layer, int x, int y)
    {
        LinearRgba pixel = layer.Pixels.Span[y * layer.Width + x];
        if (layer.ColorKey is ColorKey key && IsKey(pixel, key))
        {
            return default;
        }

        float factor = layer.Opacity;
        if (!layer.Mask.IsEmpty)
        {
            int maskX = Math.Min((int)((long)x * layer.MaskWidth / layer.Width), layer.MaskWidth - 1);
            int maskY = Math.Min((int)((long)y * layer.MaskHeight / layer.Height), layer.MaskHeight - 1);
            LinearRgba maskPixel = layer.Mask.Span[maskY * layer.MaskWidth + maskX];
            float value = layer.MaskChannel == MaskChannel.Alpha
                ? maskPixel.A
                : Math.Clamp(maskPixel.R * .2126f + maskPixel.G * .7152f + maskPixel.B * .0722f, 0, 1);
            factor *= value;
        }

        return pixel.Scale(factor);
    }

    private static bool IsKey(LinearRgba pixel, ColorKey key)
    {
        if (pixel.A <= 0)
        {
            return false;
        }

        float inverseAlpha = 1 / pixel.A;
        float red = pixel.R * inverseAlpha - key.R;
        float green = pixel.G * inverseAlpha - key.G;
        float blue = pixel.B * inverseAlpha - key.B;
        return red * red + green * green + blue * blue <= key.Tolerance * key.Tolerance;
    }
}
