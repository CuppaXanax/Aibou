using Aibou.Benchmarks.GameplayGc;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GameplayMetricsTests
{
    [Fact]
    public void BacklogCountsEvenWhenFollowingWorkIsShortAndDeadlineEqualityIsOnTime()
    {
        long First(int tick) => GameplayMetrics.Offset(tick, 60);
        TickSample[] samples =
        [
            new(0, First(1), 1, 0, 0, 0, 0),
            new(First(1), First(3) + 1, 2, 0, 0, 0, 0),
            new(First(3) + 1, First(3) + 2, 3, 0, 0, 0, 0),
            new(First(3) + 2, First(3) + 3, 4, 0, 0, 0, 0)
        ];
        var paced = GameplayMetrics.Calculate(samples, 60, true);
        Assert.Equal(2, paced.MissedDeadlines);
        Assert.Equal(2, paced.LongestMissStreak);
        Assert.Equal(1, paced.OverBudgetWork);
        Assert.Equal(2.5, paced.RaidBytesPerTick);
        var unpaced = GameplayMetrics.Calculate(samples, 60, false);
        Assert.Null(unpaced.MissedDeadlines);
        Assert.Null(unpaced.ScheduledCompletionMs);
    }

    [Fact]
    public void PercentilesUseNearestRankAndKeepTheWorstSample()
    {
        var values = Enumerable.Range(1, 1000).Reverse().Select(i => (double)i).ToArray();
        Assert.Equal(new Distribution(500, 950, 990, 999, 1000), Distribution.Of(values));
    }

    [Theory]
    [InlineData("--frames 0")]
    [InlineData("--hz 90")]
    [InlineData("--heap-mib -1")]
    [InlineData("--mode 1")]
    [InlineData("--mode loop --mode linq")]
    [InlineData("--churn-kib")]
    [InlineData("--actors 200 --entities 100")]
    [InlineData("--unknown 1")]
    public void RejectsInvalidOrAmbiguousRuns(string args) =>
        Assert.Throws<ArgumentException>(() => GameplayOptions.Parse(args.Split(' ')));
}
