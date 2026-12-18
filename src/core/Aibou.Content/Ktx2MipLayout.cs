namespace Aibou.Content;

internal static class Ktx2MipLayout
{
    internal static int GetFullMipLevelCount(uint width, uint height)
    {
        if (width == 0 || height == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "KTX2 texture dimensions must be non-zero.");
        }

        uint maxDimension = Math.Max(width, height);
        int levelCount = 1;
        while (maxDimension > 1)
        {
            maxDimension >>= 1;
            levelCount++;
        }

        return levelCount;
    }
}
