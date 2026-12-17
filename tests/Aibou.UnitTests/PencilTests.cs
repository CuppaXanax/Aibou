using System.Numerics;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PencilTests
{
    private static readonly PencilPoint[] Line = [new(new(4, 16)), new(new(92, 16))];
    private static readonly PencilBrush Smooth = new(DrawingColor.Black, 8, 0, 0, 0);

    [Fact]
    public void CumulativeLengthIsCheckedBeforeEitherPassWrites()
    {
        using SoftwareDrawingImage image = new(16, 16);
        image.Buffer.Span.Fill(77);
        byte[] before = image.Buffer.ToArray();
        PencilPoint[] zigzag = [new(new(4, 4)), new(new(500_004, 4)), new(new(4, 4)), new(new(5, 4))];
        PencilBrush brush = Smooth with { Width = 64, Search = 3 };
        Assert.Throws<ArgumentOutOfRangeException>(() => brush.Draw(image, zigzag, 1));
        Assert.Equal(before, image.Buffer.ToArray());
        brush.Draw(image, zigzag.AsSpan(0, 3), 1);
        Assert.True(Alpha(image, 4, 4) > 77);
    }

    [Fact]
    public void ConsecutiveSeedsDoNotJustShiftJitterByOneNoiseInterval()
    {
        using SoftwareDrawingImage a = new(96, 32);
        using SoftwareDrawingImage b = new(96, 32);
        PencilBrush brush = Smooth with { Jitter = 9 };
        brush.Draw(a, Line, 17);
        brush.Draw(b, Line, 18);
        // Compare the interior after compensating for one 8-pixel noise interval.
        int difference = 0, mass = 0;
        for (int x = 12; x < 76; x++)
        {
            for (int y = 0; y < a.Height; y++)
            {
                difference += Math.Abs(Alpha(a, x + 8, y) - Alpha(b, x, y));
                mass += Alpha(b, x, y);
            }
        }
        Assert.True(difference > mass / 4);
    }

    [Fact]
    public void PressureAndTaperAffectWidthAndDensityIndependentOfSampleCount()
    {
        using SoftwareDrawingImage image = new(96, 32);
        using SoftwareDrawingImage split = new(96, 32);
        PencilBrush brush = Smooth with { Taper = 18 };
        brush.Draw(image, Line, 7);
        brush.Draw(split, [Line[0], new(new(48, 16)), new(new(48, 16)), Line[1]], 7);
        Assert.True(image.Buffer.Span.SequenceEqual(split.Buffer.Span));
        Assert.True(Mass(image, 4) < Mass(image, 12));
        Assert.True(Mass(image, 12) < Mass(image, 48));
        Assert.True(Mass(image, 91) < Mass(image, 80));
        image.Buffer.Span.Clear();
        Smooth.Draw(image, [new(new(4, 16), 0), Line[1]], 7);
        Assert.True(Mass(image, 20) < Mass(image, 70));
        Assert.Equal(0, Alpha(image, 20, 13));
        Assert.True(Alpha(image, 82, 13) > 0);
    }

    [Fact]
    public void SeedChangesPaperAndMovesTheCenterlineIndependently()
    {
        using SoftwareDrawingImage a = new(96, 32);
        using SoftwareDrawingImage b = new(96, 32);
        foreach (PencilBrush brush in new[] { Smooth with { Grain = 1 }, Smooth with { Jitter = 7 }, Smooth with { Search = 10 } })
        {
            a.Buffer.Span.Clear();
            b.Buffer.Span.Clear();
            brush.Draw(a, Line, 17);
            brush.Draw(b, Line, 17);
            Assert.True(a.Buffer.Span.SequenceEqual(b.Buffer.Span));
            b.Buffer.Span.Clear();
            brush.Draw(b, Line, 41);
            Assert.False(a.Buffer.Span.SequenceEqual(b.Buffer.Span));
            if (brush.Grain == 0)
            {
                Assert.Contains(Enumerable.Range(4, 87), x => Alpha(a, x, 10) + Alpha(a, x, 21) > 0);
            }
        }
    }

    [Fact]
    public void ClippedDotAndInvalidSamplesRespectBorrowedStride()
    {
        byte[] bytes = new byte[48];
        using SoftwareDrawingImage image = new(bytes, 3, 3, 16);
        Smooth.Draw(image, [new(Vector2.Zero)], 1);
        Assert.True(Alpha(image, 0, 0) > 0);
        Assert.Equal(0, bytes[15]);
        byte[] snapshot = bytes.ToArray();
        Smooth.Draw(image, [new(new(2, 2), 0)], 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => Smooth.Draw(image, [Line[0], new(new(float.NaN, 0))], 1));
        Assert.Throws<ArgumentException>(() => Smooth.Draw(image, [], 1));
        Assert.Equal(snapshot, bytes);
    }

    [Fact]
    public void ReductionRejectsHiddenColorAndFiltersSrgbInLinearLight()
    {
        byte[] pixels = [255, 0, 0, 0, 0, 0, 255, 255];
        using SoftwareDrawingImage input = new(pixels, 2, 1, 8, DrawingPixelFormat.Rgba8UnormSrgb, DrawingAlphaMode.Straight);
        using SoftwareDrawingImage output = new(1, 1, DrawingPixelFormat.Rgba8UnormSrgb, DrawingAlphaMode.Straight);
        SoftwareLanczos plan = new(2, 1, 1, 1);
        plan.Downsample(input, output);
        Assert.Equal(new byte[] { 0, 0, 255, 128 }, output.Buffer.ToArray());
        pixels[3] = 255;
        plan.Downsample(input, output);
        Assert.Equal(new byte[] { 188, 0, 188, 255 }, output.Buffer.ToArray());
        pixels[3] = pixels[7] = 0;
        plan.Downsample(input, output);
        Assert.Equal(new byte[4], output.Buffer.ToArray());
    }

    [Fact]
    public void LargeNonintegerReductionSuppressesAliasingAndNormalizesBorders()
    {
        using SoftwareDrawingImage input = new(113, 53);
        using SoftwareDrawingImage output = new(7, 5);
        for (int i = 0; i < input.Buffer.Length; i += 4)
        {
            input.Buffer.Span[i] = (byte)((i / 4 % 2) * 255);
            input.Buffer.Span[i + 1] = 71;
            input.Buffer.Span[i + 3] = 255;
        }

        new SoftwareLanczos(113, 53, 7, 5).Downsample(input, output);
        for (int i = 0; i < output.Buffer.Length; i += 4)
        {
            Assert.InRange(output.Buffer.Span[i], (byte)123, (byte)132);
            Assert.Equal(71, output.Buffer.Span[i + 1]);
            Assert.Equal(255, output.Buffer.Span[i + 3]);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new SoftwareLanczos(2, 1, 3, 1));
    }

    [Fact]
    public void WarmSubmissionReplayAndFilterAllocateNothing()
    {
        using SoftwareDrawingImage image = new(96, 32);
        using SoftwareDrawingImage scratch = new(96, 32);
        using SoftwareDrawingImage result = new(32, 16);
        SoftwareLanczos plan = new(96, 32, 32, 16);
        PencilBrush brush = new(DrawingColor.Blue, 4, Search: 3);
        PencilSheet sheet = new(96, 32, new(24), [new(1, [new(1, [new(1, brush, [.. Line])])])], [new(0, 3, 1)]);
        void Replay()
        {
            sheet.Render(2, image, scratch);
            brush.Draw(image, Line, 37);
            plan.Downsample(image, result);
        }
        for (int i = 0; i < 10; i++)
        {
            Replay();
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            Replay();
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    private static int Alpha(SoftwareDrawingImage image, int x, int y) =>
        image.Buffer.Span[y * image.RowStrideBytes + x * 4 + 3];

    private static int Mass(SoftwareDrawingImage image, int x) =>
        Enumerable.Range(0, image.Height).Sum(y => Alpha(image, x, y));
}
