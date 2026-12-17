namespace Aibou.Animation.Vector;

/// <summary>Repairs short, bounded gaps along horizontal, vertical, and diagonal ink runs.</summary>
public static class VectorInkGapRepair
{
    /// <summary>
    /// Copies the source mask and fills zero-valued runs no longer than <paramref name="maximumGapPixels"/>
    /// when ink bounds both ends of a horizontal, vertical, or diagonal scan line and continues one
    /// pixel beyond each end.
    /// </summary>
    public static void Repair(ReadOnlySpan<byte> inkMask, int width, int height, int maximumGapPixels, Span<byte> destination)
    {
        int pixelCount = VectorInkMaskValidation.Validate(inkMask, width, height);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumGapPixels);
        if (destination.Length != pixelCount)
        {
            throw new ArgumentException($"Expected a destination with exactly {pixelCount} pixels.", nameof(destination));
        }

        byte[]? snapshot = null;
        ReadOnlySpan<byte> source = inkMask;
        if (inkMask.Overlaps(destination))
        {
            snapshot = inkMask.ToArray();
            source = snapshot;
        }
        source.CopyTo(destination);
        if (maximumGapPixels == 0)
        {
            return;
        }

        for (int y = 0; y < height; y++)
        {
            RepairLine(source, destination, width, y * width, 1, 0, width, maximumGapPixels);
        }
        for (int x = 0; x < width; x++)
        {
            RepairLine(source, destination, width, x, 0, 1, height, maximumGapPixels);
        }
        for (int x = 0; x < width; x++)
        {
            RepairLine(source, destination, width, x, 1, 1, Math.Min(width - x, height), maximumGapPixels);
        }
        for (int y = 1; y < height; y++)
        {
            RepairLine(source, destination, width, y * width, 1, 1, Math.Min(width, height - y), maximumGapPixels);
        }
        for (int x = 0; x < width; x++)
        {
            RepairLine(source, destination, width, x, -1, 1, Math.Min(x + 1, height), maximumGapPixels);
        }
        for (int y = 1; y < height; y++)
        {
            RepairLine(source, destination, width, y * width + width - 1, -1, 1, Math.Min(width, height - y), maximumGapPixels);
        }
    }

    private static void RepairLine(ReadOnlySpan<byte> source, Span<byte> destination, int width, int startIndex, int dx, int dy, int length, int maximumGapPixels)
    {
        int previousInk = -1, gapStart = -1, gapLength = 0;
        int index = startIndex;
        for (int position = 0; position < length; position++)
        {
            if (source[index] != 0)
            {
                int step = dy * width + dx;
                bool continuesAtBothEnds = gapStart >= 0 && previousInk > 0 && position + 1 < length &&
                    source[startIndex + (previousInk - 1) * step] != 0 && source[index + step] != 0;
                if (continuesAtBothEnds && gapLength <= maximumGapPixels)
                {
                    int fillIndex = startIndex + gapStart * step;
                    for (int gap = 0; gap < gapLength; gap++)
                    {
                        destination[fillIndex] = byte.MaxValue;
                        fillIndex += step;
                    }
                }
                previousInk = position;
                gapStart = -1;
                gapLength = 0;
            }
            else if (previousInk >= 0)
            {
                if (gapStart < 0)
                {
                    gapStart = position;
                }
                gapLength++;
            }

            index += dy * width + dx;
        }
    }
}
