using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VectorPaintTests
{
    [Fact]
    public void VariableWidthOutlineUsesPerPointWidthsAndRequestedCaps()
    {
        DrawingPath centerline = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(10, 0), new Vector2(20, 0)]);
        DrawingPath outline = VectorInkOutline.Create(centerline, [2, 6, 2], lineCap: DrawingLineCap.Round);

        Assert.Equal(new DrawingRect(-1, -3, 22, 6), outline.Bounds);
        Assert.True(DrawingPathHitTester.HitTestFill(outline, new Vector2(10, 2.5f)));
        Assert.False(DrawingPathHitTester.HitTestFill(outline, new Vector2(10, 3.2f)));
        Assert.True(DrawingPathHitTester.HitTestFill(outline, new Vector2(-0.5f, 0)));

        DrawingPath butt = VectorInkOutline.Create(centerline, 2);
        Assert.Equal(new DrawingRect(0, -1, 20, 2), butt.Bounds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ButtAndSquareOutlinesCoverBothSidesForEitherLineDirection(bool reverse)
    {
        Vector2 start = reverse ? new Vector2(10, 0) : Vector2.Zero;
        Vector2 end = reverse ? Vector2.Zero : new Vector2(10, 0);
        DrawingPath centerline = DrawingPath.CreatePolyline([start, end]);
        DrawingPath butt = VectorInkOutline.Create(centerline, 2, lineCap: DrawingLineCap.Butt);
        float endX = reverse ? 0.5f : 9.5f;

        Assert.True(DrawingPathHitTester.HitTestFill(butt, new Vector2(endX, 0.75f)));
        Assert.True(DrawingPathHitTester.HitTestFill(butt, new Vector2(endX, -0.75f)));
        Assert.False(DrawingPathHitTester.HitTestFill(butt, new Vector2(reverse ? -0.25f : 10.25f, 0)));

        DrawingPath square = VectorInkOutline.Create(centerline, 2, lineCap: DrawingLineCap.Square);
        float extendedStartX = reverse ? 10.5f : -0.5f;
        float extendedEndX = reverse ? -0.5f : 10.5f;
        foreach (float x in new[] { extendedStartX, extendedEndX })
        {
            Assert.True(DrawingPathHitTester.HitTestFill(square, new Vector2(x, 0.5f)));
            Assert.True(DrawingPathHitTester.HitTestFill(square, new Vector2(x, -0.5f)));
        }
        Assert.False(DrawingPathHitTester.HitTestFill(square, new Vector2(reverse ? -1.25f : 11.25f, 0)));
    }

    [Fact]
    public void VariableWidthOutlineValidatesSamplesAndClosedSeam()
    {
        DrawingPath open = DrawingPath.CreatePolyline([Vector2.Zero, new Vector2(5, 0)]);
        Assert.Throws<ArgumentException>(() => VectorInkOutline.Create(open, new float[] { 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => VectorInkOutline.Create(open, new float[] { 1, float.NaN }));

        DrawingPath closed = new DrawingPathBuilder().MoveTo(Vector2.Zero).LineTo(new(5, 0))
            .LineTo(new(5, 5)).LineTo(new(0, 5)).Close().Build();
        Assert.Throws<ArgumentException>(() => VectorInkOutline.Create(closed, new float[] { 1, 1, 1, 1, 2 }));
    }

    [Fact]
    public void RegionMapLabelsFourConnectedAreasAndCopiesReusableMasks()
    {
        byte[] ink = CreateBoxMask(7, 7);
        ink[1 * 7 + 1] = 128;
        VectorInkRegionMap regions = VectorInkRegionMap.Detect(ink, 7, 7);

        Assert.Equal(2, regions.Regions.Count);
        Assert.Equal(0, regions.GetLabelAt(1, 1));
        Assert.Equal(1, regions.GetLabelAt(0, 0));
        Assert.Equal(2, regions.GetLabelAt(2, 2));
        Assert.False(regions.GetRegion(1).IsEnclosed);
        Assert.True(regions.GetRegion(2).IsEnclosed);
        Assert.Equal(9, regions.GetRegion(2).PixelCount);
        Assert.Equal(new DrawingRect(2, 2, 3, 3), regions.GetRegion(2).Bounds);

        byte[] enclosed = new byte[49];
        regions.CopyEnclosedMask(enclosed);
        Assert.Equal(9, enclosed.Count(value => value != 0));
        byte[] oneRegion = new byte[49];
        regions.CopyRegionMask(2, oneRegion);
        Assert.Equal(enclosed, oneRegion);
        Assert.Throws<ArgumentOutOfRangeException>(() => regions.CopyRegionMask(0, new byte[49]));
        Assert.Throws<ArgumentException>(() => regions.CopyEnclosedMask(new byte[48]));
    }

    [Fact]
    public void UnderpaintOverlapsOnlyTheInnerEdgeOfInk()
    {
        byte[] ink = CreateBoxMask(7, 7);
        ink[3 * 7 + 2] = 255;
        var map = VectorInkRegionMap.Detect(ink, 7, 7);
        map.CopyUnderpaintMask(ink);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 255, 255, 0 }, ink[21..28]);
    }

    [Fact]
    public void GapRepairFillsOnlyBoundedRunsWithinLimitAndSupportsInPlaceUse()
    {
        const int width = 8, height = 6;
        byte[] ink = new byte[width * height];
        ink[1 * width] = 255;
        ink[1 * width + 1] = 255;
        ink[1 * width + 3] = 255;
        ink[1 * width + 4] = 255;
        ink[3 * width] = 255;
        ink[3 * width + 1] = 255;
        ink[3 * width + 4] = 255;
        ink[3 * width + 5] = 255;
        ink[0 * width + 6] = 255;
        ink[1 * width + 6] = 255;
        ink[3 * width + 6] = 255;
        ink[4 * width + 6] = 255;
        byte[] repaired = new byte[ink.Length];

        VectorInkGapRepair.Repair(ink, width, height, maximumGapPixels: 1, repaired);

        Assert.Equal(byte.MaxValue, repaired[1 * width + 2]);
        Assert.Equal((byte)0, repaired[3 * width + 2]);
        Assert.Equal((byte)0, repaired[3 * width + 3]);
        Assert.Equal(byte.MaxValue, repaired[2 * width + 6]);
        VectorInkGapRepair.Repair(ink, width, height, maximumGapPixels: 1, ink);
        Assert.Equal(byte.MaxValue, ink[1 * width + 2]);
    }

    [Fact]
    public void GapRepairBridgesDiagonalSegmentsOnlyWhenTheyContinuePastTheGap()
    {
        const int size = 7;
        byte[] diagonal = new byte[size * size];
        diagonal[1 * size + 1] = 255;
        diagonal[2 * size + 2] = 255;
        diagonal[4 * size + 4] = 255;
        diagonal[5 * size + 5] = 255;
        byte[] repaired = new byte[diagonal.Length];

        VectorInkGapRepair.Repair(diagonal, size, size, maximumGapPixels: 1, repaired);

        Assert.Equal(byte.MaxValue, repaired[3 * size + 3]);
    }

    [Fact]
    public void PaletteFillMapsLabelsWithoutReanalyzingAndKeepsExteriorUnfilled()
    {
        VectorInkRegionMap regions = VectorInkRegionMap.Detect(CreateBoxMask(7, 7), 7, 7);
        DrawingColor[] palette = [DrawingColor.Red, DrawingColor.Blue];
        int[] assignments = [-1, 0];
        VectorPaletteFill fill = VectorPaletteFill.Create(regions, palette, assignments);
        palette[0] = DrawingColor.Green;
        assignments[1] = 1;

        Assert.Equal(DrawingColor.Red, fill.Palette[0]);
        Assert.Equal(0, fill.GetPaletteIndex(2));
        Assert.True(fill.TryGetColor(2, out DrawingColor centerColor));
        Assert.Equal(DrawingColor.Red, centerColor);
        Assert.False(fill.TryGetColor(1, out _));

        DrawingColor[] pixels = new DrawingColor[49];
        fill.CopyPixels(pixels);
        Assert.Equal(DrawingColor.Red, pixels[3 * 7 + 3]);
        Assert.Equal(DrawingColor.Transparent, pixels[0]);
        Assert.Equal(DrawingColor.Transparent, pixels[1 * 7 + 1]);
        Assert.Throws<ArgumentException>(() => VectorPaletteFill.Create(regions, [DrawingColor.White], [0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => VectorPaletteFill.Create(regions, [DrawingColor.White], [-1, 1]));
    }

    [Fact]
    public void SharedMaskValidationRejectsDimensionsAndMismatchedInputLength()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VectorInkRegionMap.Detect(new byte[1], 0, 1));
        Assert.Throws<ArgumentException>(() => VectorInkRegionMap.Detect(new byte[1], 2, 1));
        Assert.Throws<ArgumentException>(() => VectorInkGapRepair.Repair(new byte[1], 1, 1, 1, new byte[2]));
    }

    private static byte[] CreateBoxMask(int width, int height)
    {
        byte[] mask = new byte[width * height];
        for (int x = 1; x <= 5; x++)
        {
            mask[width + x] = byte.MaxValue;
            mask[5 * width + x] = byte.MaxValue;
        }
        for (int y = 2; y <= 4; y++)
        {
            mask[y * width + 1] = byte.MaxValue;
            mask[y * width + 5] = byte.MaxValue;
        }
        return mask;
    }
}
