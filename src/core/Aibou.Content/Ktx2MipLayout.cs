namespace Aibou.Content;

/// <summary>Shared KTX2 mip-chain rules used by both texture cookers and the runtime reader.</summary>
public static class Ktx2MipLayout
{
    /// <summary>Returns the number of levels in a full mip chain, down to and including 1x1.</summary>
    public static int GetFullMipLevelCount(uint width, uint height)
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
