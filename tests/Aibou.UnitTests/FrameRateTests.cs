using Aibou.Core.Time;
using Xunit;

namespace Aibou.UnitTests;

public sealed class FrameRateTests
{
    [Fact]
    public void FractionalFramesPartitionAudioAcrossPrerollAndLongRuns()
    {
        FrameRate video = new(60000, 2002);
        FrameRate audio = new(48000);
        Assert.Equal(new FrameRate(30000, 1001), video);
        Assert.Equal(-1602, video.ConvertFloor(-1, audio));
        Assert.Equal(-8008, video.ConvertFloor(-5, audio));
        Assert.Equal(1601, video.ConvertFloor(1, audio));
        Assert.Equal(3203, video.ConvertFloor(2, audio));
        Assert.Equal(4804800000L, video.ConvertFloor(3000000, audio));
        long frame = 0;
        AllocationGate.AssertZeroAllocation(() => video.ConvertFloor(frame++, audio));
    }

    [Fact]
    public void WideIntermediatesAreExactAndInvalidConversionsFail()
    {
        FrameRate rate = new(int.MaxValue, int.MaxValue - 1);
        Assert.Equal(long.MinValue, rate.ConvertFloor(long.MinValue, rate));
        Assert.Equal(long.MaxValue, rate.ConvertFloor(long.MaxValue, rate));
        Assert.Throws<OverflowException>(() => rate.ConvertFloor(long.MaxValue, new FrameRate(2)));
        Assert.Throws<InvalidOperationException>(() => default(FrameRate).ConvertFloor(0, rate));
        Assert.Throws<ArgumentException>(() => rate.ConvertFloor(0, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameRate(1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FrameRate(-1));
    }
}
