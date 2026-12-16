using System.Buffers.Binary;
using Aibou.GameTest;
using Aibou.GameTest.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GameTestRenderingTests
{
    [Fact]
    public void GameScenario_GivenWhenThen_PassesAndRecordsTimeline()
    {
        int score = 0;
        var ctx = new GameTestContext("PlayerScoresCombo");
        ctx.OnTick += _ => score++;

        GameTestResult result = GameScenario.Create("Player scores combo")
            .Given("a fresh arena", _ => score = 10)
            .When("the player advances 5 ticks", c => c.AdvanceTicks(5))
            .Then("score increases to 15", _ => Assert.Equal(15, score))
            .Run(ctx);

        Assert.True(result.Passed);
        Assert.Equal(5, result.TicksExecuted);
        Assert.Contains(ctx.Timeline, e => e.Category == "Given" && e.Message == "a fresh arena");
        Assert.Contains(ctx.Timeline, e => e.Category == "When" && e.Message == "the player advances 5 ticks");
        Assert.Contains(ctx.Timeline, e => e.Category == "Then" && e.Message == "score increases to 15");
    }

    [Fact]
    public void GameScenario_WhenStepFails_ReturnsStructuredFailureWithReplayArtifact()
    {
        var ctx = new GameTestContext("BrokenPortalScenario");

        GameTestResult result = GameScenario.Create("Portal handoff")
            .Given("two open portals", _ => { })
            .When("crate enters portal", c => c.AdvanceTicks(3))
            .Then("crate emerges at exit", _ => throw new GameTestFailureException("Crate stopped at wall"))
            .Run(ctx);

        Assert.False(result.Passed);
        Assert.Contains("[Then crate emerges at exit]", result.FailureMessage);
        Assert.Contains("Crate stopped at wall", result.FailureMessage);
        Assert.NotNull(result.Replay);
    }

    [Fact]
    public void GameTestFrameCapture_EncodesValidPngAndDetectsBlankVsChangedFrames()
    {
        byte[] gradient = new byte[16 * 8 * 4];
        byte[] flat = new byte[16 * 8 * 4];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                int o = (y * 16 + x) * 4;
                gradient[o] = (byte)(x * 16);
                gradient[o + 1] = (byte)(y * 32);
                gradient[o + 2] = 128;
                gradient[o + 3] = 255;
                flat[o] = 20;
                flat[o + 1] = 20;
                flat[o + 2] = 20;
                flat[o + 3] = 255;
            }
        }

        var gradCapture = new GameTestFrameCapture(16, 8, gradient);
        var flatCapture = new GameTestFrameCapture(16, 8, flat);

        GameTestVisualCapture.AssertFrameNotBlank(gradCapture, minDistinctColors: 16, label: "gradient");
        Assert.Throws<GameTestFailureException>(() =>
            GameTestVisualCapture.AssertFrameNotBlank(flatCapture, minDistinctColors: 8, label: "flat"));

        GameTestVisualCapture.AssertVisualChange(flatCapture, gradCapture, minMeanRgbDiff: 5f);
        Assert.Throws<GameTestFailureException>(() =>
            GameTestVisualCapture.AssertVisualChange(gradCapture, gradCapture, minMeanRgbDiff: 1f));

        using var ms = new MemoryStream();
        gradCapture.WritePng(ms);
        byte[] png = ms.ToArray();
        Assert.True(png.Length > 33);
        Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], png[..8]);
        Assert.Equal(16u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(8u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
    }

    [Fact]
    public void GameTestFilmstripRecorder_StitchesMostRecentFramesHorizontally()
    {
        var recorder = new GameTestFilmstripRecorder(maxFrames: 3);
        for (int f = 0; f < 5; f++)
        {
            byte[] rgba = new byte[4 * 4 * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = (byte)(f * 50);
                rgba[i + 3] = 255;
            }
            recorder.RecordFrame(new GameTestFrameCapture(4, 4, rgba));
        }

        Assert.Equal(3, recorder.FrameCount);
        string tempPng = Path.Combine(Path.GetTempPath(), $"aibou-filmstrip-{Guid.NewGuid():N}.png");
        try
        {
            Assert.True(recorder.TrySaveFilmstripPng(tempPng));
            byte[] png = File.ReadAllBytes(tempPng);
            Assert.Equal([137, 80, 78, 71, 13, 10, 26, 10], png[..8]);
            // 3 frames * 4px wide = 12px wide, 4px tall
            Assert.Equal(12u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)));
            Assert.Equal(4u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
        }
        finally
        {
            if (File.Exists(tempPng))
            {
                File.Delete(tempPng);
            }
        }
    }
}
