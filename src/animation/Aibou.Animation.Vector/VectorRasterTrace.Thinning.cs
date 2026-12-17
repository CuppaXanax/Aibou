namespace Aibou.Animation.Vector;

public static partial class VectorRasterTrace
{
    private static byte[] Thin(
        ReadOnlySpan<byte> inkMask,
        int width,
        int height,
        out int skeletonWidth,
        out int skeletonHeight)
    {
        if (width > int.MaxValue - 2 || height > int.MaxValue - 2)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The padded mask is too large to process.");
        }

        skeletonWidth = width + 2;
        skeletonHeight = height + 2;
        long paddedCount = (long)skeletonWidth * skeletonHeight;
        if (paddedCount > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The padded mask is too large to process.");
        }

        byte[] skeleton = new byte[(int)paddedCount];
        for (int y = 0; y < height; y++)
        {
            int sourceOffset = y * width;
            int destinationOffset = (y + 1) * skeletonWidth + 1;
            for (int x = 0; x < width; x++)
            {
                skeleton[destinationOffset + x] = inkMask[sourceOffset + x] == 0 ? (byte)0 : byte.MaxValue;
            }
        }

        List<int> removals = [];
        bool changed;
        do
        {
            changed = false;
            for (int subiteration = 0; subiteration < 2; subiteration++)
            {
                removals.Clear();
                for (int y = 1; y < skeletonHeight - 1; y++)
                {
                    int row = y * skeletonWidth;
                    for (int x = 1; x < skeletonWidth - 1; x++)
                    {
                        int index = row + x;
                        if (skeleton[index] == 0)
                        {
                            continue;
                        }

                        int north = skeleton[index - skeletonWidth] == 0 ? 0 : 1;
                        int northEast = skeleton[index - skeletonWidth + 1] == 0 ? 0 : 1;
                        int east = skeleton[index + 1] == 0 ? 0 : 1;
                        int southEast = skeleton[index + skeletonWidth + 1] == 0 ? 0 : 1;
                        int south = skeleton[index + skeletonWidth] == 0 ? 0 : 1;
                        int southWest = skeleton[index + skeletonWidth - 1] == 0 ? 0 : 1;
                        int west = skeleton[index - 1] == 0 ? 0 : 1;
                        int northWest = skeleton[index - skeletonWidth - 1] == 0 ? 0 : 1;
                        int neighbors = north + northEast + east + southEast + south + southWest + west + northWest;
                        if (neighbors < 2 || neighbors > 6 ||
                            CountTransitions(north, northEast, east, southEast, south, southWest, west, northWest) != 1)
                        {
                            continue;
                        }

                        bool remove = subiteration == 0
                            ? north * east * south == 0 && east * south * west == 0
                            : north * east * west == 0 && north * south * west == 0;
                        if (remove)
                        {
                            removals.Add(index);
                        }
                    }
                }

                if (removals.Count > 0)
                {
                    changed = true;
                    foreach (int index in removals)
                    {
                        skeleton[index] = 0;
                    }
                }
            }
        }
        while (changed);

        return skeleton;
    }

    private static int CountTransitions(
        int north,
        int northEast,
        int east,
        int southEast,
        int south,
        int southWest,
        int west,
        int northWest) =>
        (north == 0 && northEast != 0 ? 1 : 0) +
        (northEast == 0 && east != 0 ? 1 : 0) +
        (east == 0 && southEast != 0 ? 1 : 0) +
        (southEast == 0 && south != 0 ? 1 : 0) +
        (south == 0 && southWest != 0 ? 1 : 0) +
        (southWest == 0 && west != 0 ? 1 : 0) +
        (west == 0 && northWest != 0 ? 1 : 0) +
        (northWest == 0 && north != 0 ? 1 : 0);
}
