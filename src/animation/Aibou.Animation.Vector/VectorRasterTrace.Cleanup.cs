namespace Aibou.Animation.Vector;

public static partial class VectorRasterTrace
{
    /// <summary>
    /// Returns a normalized mask after removing small 4-connected ink components and filling small
    /// enclosed 4-connected background holes.
    /// </summary>
    /// <param name="inkMask">Row-major mask; every nonzero byte is ink.</param>
    /// <param name="width">Mask width in pixels.</param>
    /// <param name="height">Mask height in pixels.</param>
    /// <param name="minimumComponentPixels">Ink components smaller than this are removed.</param>
    /// <param name="maximumHolePixels">Enclosed holes no larger than this are filled; zero disables filling.</param>
    /// <returns>A new tightly packed mask containing only zero and 255 values.</returns>
    public static byte[] CleanupMask(
        ReadOnlySpan<byte> inkMask,
        int width,
        int height,
        int minimumComponentPixels = 1,
        int maximumHolePixels = 0)
    {
        int pixelCount = VectorInkMaskValidation.Validate(inkMask, width, height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumComponentPixels);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumHolePixels);

        byte[] result = new byte[pixelCount];
        for (int i = 0; i < pixelCount; i++)
        {
            result[i] = inkMask[i] == 0 ? (byte)0 : byte.MaxValue;
        }

        int[] queue = new int[pixelCount];
        byte[] visited = new byte[pixelCount];
        for (int index = 0; index < pixelCount; index++)
        {
            if (result[index] == 0 || visited[index] != 0)
            {
                continue;
            }

            int count = FloodFill(result, visited, queue, width, height, index, ink: true, touchesBorder: out _);
            if (count < minimumComponentPixels)
            {
                for (int i = 0; i < count; i++)
                {
                    result[queue[i]] = 0;
                }
            }
        }

        if (maximumHolePixels == 0)
        {
            return result;
        }

        Array.Clear(visited);
        for (int index = 0; index < pixelCount; index++)
        {
            if (result[index] != 0 || visited[index] != 0)
            {
                continue;
            }

            int count = FloodFill(result, visited, queue, width, height, index, ink: false, touchesBorder: out bool touchesBorder);
            if (!touchesBorder && count <= maximumHolePixels)
            {
                for (int i = 0; i < count; i++)
                {
                    result[queue[i]] = byte.MaxValue;
                }
            }
        }

        return result;
    }

    private static int FloodFill(
        byte[] mask,
        byte[] visited,
        int[] queue,
        int width,
        int height,
        int start,
        bool ink,
        out bool touchesBorder)
    {
        byte target = ink ? byte.MaxValue : (byte)0;
        int head = 0;
        int tail = 0;
        queue[tail++] = start;
        visited[start] = 1;
        touchesBorder = false;
        while (head < tail)
        {
            int index = queue[head++];
            int x = index % width;
            int y = index / width;
            touchesBorder |= x == 0 || y == 0 || x == width - 1 || y == height - 1;

            if (x > 0)
            {
                Enqueue(index - 1);
            }
            if (x + 1 < width)
            {
                Enqueue(index + 1);
            }
            if (y > 0)
            {
                Enqueue(index - width);
            }
            if (y + 1 < height)
            {
                Enqueue(index + width);
            }
        }

        return tail;

        void Enqueue(int neighbor)
        {
            if (visited[neighbor] == 0 && mask[neighbor] == target)
            {
                visited[neighbor] = 1;
                queue[tail++] = neighbor;
            }
        }
    }
}
