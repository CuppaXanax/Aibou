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
        for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
        {
            CompositingLayer layer = layers[layerIndex];
            if (layer.Pixels.Span.Overlaps(output) || layer.Mask.Span.Overlaps(output))
            {
                throw new ArgumentException("Source and mask storage must not overlap the destination.", nameof(destination));
            }
        }

        output.Clear();
        for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
        {
            CompositingLayer layer = layers[layerIndex];
            _ = layer.TryGetInverse(out Matrix3x2 inverse);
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

                    if (!TryApplyFilters(layer, sourceX, sourceY, out LinearRgba pixel))
                    {
                        continue;
                    }

                    int destinationIndex = y * width + x;
                    output[destinationIndex] = Blend(pixel, output[destinationIndex], layer.BlendMode);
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

    internal static bool TryApplyFilters(CompositingLayer layer, int x, int y, out LinearRgba filtered)
    {
        LinearRgba pixel = layer.Pixels.Span[y * layer.Width + x];
        if (layer.ColorKey is ColorKey key && IsKey(pixel, key))
        {
            filtered = default;
            return false;
        }

        float factor = layer.Opacity;
        if (!layer.Mask.IsEmpty)
        {
            int maskX = Math.Min((int)((long)x * layer.MaskWidth / layer.Width), layer.MaskWidth - 1);
            int maskY = Math.Min((int)((long)y * layer.MaskHeight / layer.Height), layer.MaskHeight - 1);
            LinearRgba maskPixel = layer.Mask.Span[maskY * layer.MaskWidth + maskX];
            float value = layer.MaskChannel == MaskChannel.Alpha
                ? Math.Clamp(maskPixel.A, 0, 1)
                : Math.Clamp(maskPixel.R * .2126f + maskPixel.G * .7152f + maskPixel.B * .0722f, 0, 1);
            factor *= value;
        }

        filtered = pixel.Scale(factor);
        return factor > 0;
    }

    private static LinearRgba Blend(LinearRgba source, LinearRgba destination, CompositingBlendMode mode)
    {
        float inverseSourceAlpha = 1 - source.A;
        float inverseDestinationAlpha = 1 - destination.A;
        return mode switch
        {
            CompositingBlendMode.SourceOver => LinearRgba.Over(source, destination),
            CompositingBlendMode.Additive => new LinearRgba(
                source.R + destination.R,
                source.G + destination.G,
                source.B + destination.B,
                Math.Clamp(source.A + destination.A, 0, 1)),
            CompositingBlendMode.Multiply => new LinearRgba(
                source.R * destination.R + source.R * inverseDestinationAlpha + destination.R * inverseSourceAlpha,
                source.G * destination.G + source.G * inverseDestinationAlpha + destination.G * inverseSourceAlpha,
                source.B * destination.B + source.B * inverseDestinationAlpha + destination.B * inverseSourceAlpha,
                source.A + destination.A * inverseSourceAlpha),
            CompositingBlendMode.Screen => new LinearRgba(
                source.R + destination.R - source.R * destination.R,
                source.G + destination.G - source.G * destination.G,
                source.B + destination.B - source.B * destination.B,
                source.A + destination.A * inverseSourceAlpha),
            CompositingBlendMode.Holdout => destination.Scale(inverseSourceAlpha),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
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
