using System.Numerics;
using System.Reflection;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DrawingSoftwareTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MiteredRectangleCoversBothHalvesOfEveryCorner(bool reverse)
    {
        Vector2[] points = [new(4, 4), new(12, 4), new(12, 12), new(4, 12)];
        if (reverse)
        {
            Array.Reverse(points);
        }

        using SoftwareDrawingDevice device = new();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(16, 16);
        using (var canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            canvas.StrokePath(DrawingPath.CreatePolygon(points), DrawingBrush.Solid(DrawingColor.White),
                new DrawingStrokeStyle(4, DrawingLineCap.Butt, DrawingLineJoin.Miter));
        }

        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                bool outer = x is >= 2 and < 14 && y is >= 2 and < 14;
                bool inner = x is >= 6 and < 10 && y is >= 6 and < 10;
                Assert.Equal(outer && !inner ? 255 : 0, target.Image.Buffer.Span[(y * 16 + x) * 4 + 3]);
            }
        }
    }

    [Fact]
    public void WrapsCustomStrideAndWritesIntoCallerMemory()
    {
        byte[] storage = new byte[24];
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = device.CreateTargetFromBuffer(storage, 2, 2, 12);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.Clear(DrawingColor.Transparent);
        canvas.FillRect(new DrawingRect(1, 0, 1, 1), DrawingBrush.Solid(DrawingColor.Red));

        Assert.Equal(255, storage[4]);
        Assert.Equal(255, storage[7]);
        Assert.Equal(0, storage[8]);
        Assert.Equal(0, storage[12 + 4]);
        Assert.Equal(new DrawingRect(0, 0, 2, 2), target.DirtyBounds);
    }

    [Fact]
    public void ConvertsBgraStraightToRgbaPremultipliedWithoutChangingSource()
    {
        byte[] source = [30, 60, 200, 128];
        using SoftwareDrawingImage image = new(1, 1);
        image.UpdateRegion(new DrawingRect(0, 0, 1, 1), source, 4, DrawingPixelFormat.Bgra8Unorm, DrawingAlphaMode.Straight);

        Assert.Equal(new byte[] { 100, 30, 15, 128 }, image.Buffer.ToArray());
        Assert.Equal(new byte[] { 30, 60, 200, 128 }, source);
    }

    [Fact]
    public void BlitHandlesAliasedOverlappingRegions()
    {
        using SoftwareDrawingImage image = new(4, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        for (int x = 0; x < 4; x++)
        {
            image.Buffer.Span[x * 4] = (byte)(x + 1);
        }

        image.Blit(image, new DrawingRect(0, 0, 3, 1), 1, 0);

        Assert.Equal((byte)1, image.Buffer.Span[0]);
        Assert.Equal((byte)1, image.Buffer.Span[4]);
        Assert.Equal((byte)2, image.Buffer.Span[8]);
        Assert.Equal((byte)3, image.Buffer.Span[12]);
    }

    [Fact]
    public void AntialiasedFillProducesPartialCoverageAtFractionalEdges()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(2, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.FillRect(new DrawingRect(.5f, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));

        Assert.InRange(target.Image.Buffer.Span[3], (byte)120, (byte)136);
        Assert.InRange(target.Image.Buffer.Span[7], (byte)120, (byte)136);
    }

    [Fact]
    public void IsolatedLayerOpacityAppliesOnceToOverlappingShapes()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(2, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.PushLayer(new DrawingLayerDesc(opacity: .5f));
        canvas.FillRect(new DrawingRect(0, 0, 2, 1), DrawingBrush.Solid(DrawingColor.Red));
        canvas.FillRect(new DrawingRect(0, 0, 2, 1), DrawingBrush.Solid(DrawingColor.Blue));
        canvas.PopLayer();

        Assert.InRange(target.Image.Buffer.Span[3], (byte)126, (byte)129);
        Assert.InRange(target.Image.Buffer.Span[7], (byte)126, (byte)129);
        Assert.Equal(0, target.Image.Buffer.Span[4]);
        Assert.InRange(target.Image.Buffer.Span[6], (byte)126, (byte)129);
    }

    [Fact]
    public void NestedClipAndBlendModesRespectPremultipliedAlpha()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(3, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.ClipRect(new DrawingRect(1, 0, 2, 1));
        canvas.BlendMode = DrawingBlendMode.Source;
        canvas.FillRect(new DrawingRect(0, 0, 3, 1), DrawingBrush.Solid(new DrawingColor(1, 0, 0, .5f)));

        Assert.Equal(0, target.Image.Buffer.Span[3]);
        Assert.InRange(target.Image.Buffer.Span[7], (byte)126, (byte)129);
        Assert.InRange(target.Image.Buffer.Span[11], (byte)126, (byte)129);
        Assert.InRange(target.Image.Buffer.Span[4], (byte)126, (byte)129);
        Assert.Equal(0, target.Image.Buffer.Span[5]);
    }

    [Fact]
    public void EvenOddPathFillLeavesNestedHoleTransparent()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(5, 5);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingPathBuilder builder = new() { FillRule = DrawingFillRule.EvenOdd };
        DrawingPath path = builder.AddRect(new DrawingRect(0, 0, 5, 5)).AddRect(new DrawingRect(1, 1, 3, 3)).Build();

        canvas.FillPath(path, DrawingBrush.Solid(DrawingColor.White));

        Assert.Equal(255, target.Image.Buffer.Span[3]);
        Assert.Equal(0, target.Image.Buffer.Span[(2 * target.Image.RowStrideBytes) + 2 * 4 + 3]);
    }

    [Fact]
    public void PathClipAndDashedStrokeRestrictRasterCoverage()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(5, 3);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.ClipPath(DrawingPath.CreateRect(new DrawingRect(1, 0, 3, 3)));
        canvas.FillRect(new DrawingRect(0, 0, 5, 3), DrawingBrush.Solid(DrawingColor.White));
        Assert.Equal(0, target.Image.Buffer.Span[3]);
        Assert.Equal(255, target.Image.Buffer.Span[4 + 3]);

        canvas.Clear(DrawingColor.Transparent);
        DrawingStrokeStyle dashed = new(1, DrawingLineCap.Butt, DrawingLineJoin.Miter, 10, [1, 1]);
        canvas.DrawLine(new Vector2(0, 1.5f), new Vector2(5, 1.5f), DrawingBrush.Solid(DrawingColor.White), dashed);
        Assert.True(target.Image.Buffer.Span[target.Image.RowStrideBytes + 2 * 4 + 3] > 0);
    }

    [Fact]
    public void StrokeMeshCompositesCombinedCoverageWithoutDiagonalSeams()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(10, 10, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.DrawLine(new Vector2(1, 1), new Vector2(9, 9), DrawingBrush.Solid(DrawingColor.White),
            new DrawingStrokeStyle(4));

        for (int y = 2; y < 8; y++)
        {
            for (int x = 2; x < 8; x++)
            {
                if (Math.Abs(x - y) > 1)
                {
                    continue;
                }

                int offset = y * target.Image.RowStrideBytes + x * 4;
                Assert.Equal(255, target.Image.Buffer.Span[offset + 3]);
                Assert.Equal(255, target.Image.Buffer.Span[offset]);
            }
        }
    }

    [Fact]
    public void OpenPathFillUsesImpliedClosingEdge()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(4, 4);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingPath triangle = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(4, 0), new Vector2(0, 4)]);

        canvas.FillPath(triangle, DrawingBrush.Solid(DrawingColor.White));

        Assert.Equal(255, target.Image.Buffer.Span[(1 * target.Image.RowStrideBytes) + 1 * 4 + 3]);
        Assert.Equal(0, target.Image.Buffer.Span[(3 * target.Image.RowStrideBytes) + 3 * 4 + 3]);
    }

    [Fact]
    public void SourceBlendAppliesOpacityOnlyOnce()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(1, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.BlendMode = DrawingBlendMode.Source;
        canvas.Opacity = .5f;
        canvas.FillRect(new DrawingRect(0, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));

        Assert.Equal(128, target.Image.Buffer.Span[3]);
    }

    [Fact]
    public void RestoringClipReturnsMaskToDevicePool()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(2, 2);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.Save();
        canvas.ClipRect(new DrawingRect(0, 0, 1, 1));
        canvas.Restore();

        List<byte[]> pool = (List<byte[]>)typeof(SoftwareDrawingDevice)
            .GetField("_scratch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(device)!;
        Assert.Single(pool);
        Assert.Equal(4, pool[0].Length);
    }

    [Fact]
    public void DeviceRentSelectsSmallestSuitablePooledBuffer()
    {
        using SoftwareDrawingDevice device = new();
        List<byte[]> pool = (List<byte[]>)typeof(SoftwareDrawingDevice)
            .GetField("_scratch", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(device)!;
        byte[] undersized = new byte[8], large = new byte[64], bestFit = new byte[24];
        pool.Add(undersized);
        pool.Add(large);
        pool.Add(bestFit);

        byte[] rented = (byte[])typeof(SoftwareDrawingDevice)
            .GetMethod("Rent", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(device, [16])!;

        Assert.Same(bestFit, rented);
        Assert.Contains(undersized, pool);
        Assert.Contains(large, pool);
        Assert.DoesNotContain(bestFit, pool);
    }

    [Fact]
    public void LinearGradientHonorsRepeatAndMirrorExtension()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget repeated = (SoftwareDrawingTarget)device.CreateTarget(3, 1);
        using SoftwareDrawingTarget mirrored = (SoftwareDrawingTarget)device.CreateTarget(3, 1);
        DrawingGradientStop[] stops = [new(0, DrawingColor.Black), new(1, DrawingColor.White)];
        DrawingBrush repeat = DrawingBrush.LinearGradient(Vector2.Zero, new Vector2(2, 0), stops, DrawingExtendMode.Repeat);
        DrawingBrush mirror = DrawingBrush.LinearGradient(Vector2.Zero, new Vector2(2, 0), stops, DrawingExtendMode.Mirror);

        using (SoftwareDrawingCanvas canvas = device.BeginDraw(repeated))
        {
            canvas.FillRect(new DrawingRect(0, 0, 3, 1), repeat);
        }

        using (SoftwareDrawingCanvas canvas = device.BeginDraw(mirrored))
        {
            canvas.FillRect(new DrawingRect(0, 0, 3, 1), mirror);
        }

        Assert.Equal(repeated.Image.Buffer.Span[0], repeated.Image.Buffer.Span[8]);
        Assert.Equal(mirrored.Image.Buffer.Span[4], mirrored.Image.Buffer.Span[8]);
        Assert.NotEqual(repeated.Image.Buffer.Span[4], repeated.Image.Buffer.Span[8]);
    }

    [Fact]
    public void RadialGradientSamplesFromItsCenterAndClampsAtItsRadius()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(3, 3, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingGradientStop[] stops = [new(0, DrawingColor.Black), new(1, DrawingColor.White)];
        DrawingBrush radial = DrawingBrush.RadialGradient(new Vector2(1.5f, 1.5f), 1, stops);
        canvas.FillRect(new DrawingRect(0, 0, 3, 3), radial);

        Assert.Equal(0, target.Image.Buffer.Span[(1 * target.Image.RowStrideBytes) + 1 * 4]);
        Assert.Equal(255, target.Image.Buffer.Span[0]);
    }

    [Fact]
    public void GaussianBlurAndColorMatrixEffectsAreAppliedToLayers()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(3, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.PushLayer(new DrawingLayerDesc(effect: DrawingImageEffect.GaussianBlur(1)));
        canvas.FillRect(new DrawingRect(1, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
        canvas.PopLayer();
        Assert.True(target.Image.Buffer.Span[3] > 0);

        canvas.PushLayer(new DrawingLayerDesc(effect: DrawingImageEffect.ColorMatrix(DrawingColorMatrix.Grayscale)));
        canvas.Clear(DrawingColor.Red);
        canvas.PopLayer();
        Assert.Equal(target.Image.Buffer.Span[0], target.Image.Buffer.Span[1]);
        Assert.Equal(target.Image.Buffer.Span[1], target.Image.Buffer.Span[2]);
    }

    [Fact]
    public void DropShadowUsesBlurredAlphaAndOffset()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(3, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.PushLayer(new DrawingLayerDesc(effect: DrawingImageEffect.DropShadow(1, new Vector2(1, 0), new DrawingColor(0, 0, 0, .5f))));
        canvas.FillRect(new DrawingRect(0, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
        canvas.PopLayer();

        Assert.True(target.Image.Buffer.Span[3] > 0);
        Assert.True(target.Image.Buffer.Span[7] > 0);
    }

    [Fact]
    public void DropShadowExpansionRemainsInsideParentClip()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(3, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.ClipRect(new DrawingRect(.5f, 0, .5f, 1));
        canvas.PushLayer(new DrawingLayerDesc(effect: DrawingImageEffect.DropShadow(0, new Vector2(1, 0), DrawingColor.Black)));
        canvas.FillRect(new DrawingRect(0, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
        canvas.PopLayer();

        Assert.InRange(target.Image.Buffer.Span[3], (byte)126, (byte)129);
        Assert.Equal(0, target.Image.Buffer.Span[4 + 3]);
    }

    [Fact]
    public void ColorMatrixClampsBoostedChannelsBeforePremultiplication()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(1, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingColorMatrix matrix = new(
            2, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 2,
            0, 0, 0, 0);
        canvas.PushLayer(new DrawingLayerDesc(effect: DrawingImageEffect.ColorMatrix(matrix)));
        canvas.Clear(new DrawingColor(.75f, 0, 0, .25f));
        canvas.PopLayer();

        Assert.InRange(target.Image.Buffer.Span[0], (byte)127, (byte)128);
        Assert.InRange(target.Image.Buffer.Span[3], (byte)127, (byte)128);
    }

    [Fact]
    public void AllPorterDuffAndArtisticBlendModesExecute()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(1, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingBlendMode[] modes = Enum.GetValues<DrawingBlendMode>();
        Assert.Equal(11, modes.Length);
        byte[] expectedAlpha = [255, 128, 255, 128, 0, 128, 128, 0, 255, 255, 255];
        for (int i = 0; i < modes.Length; i++)
        {
            canvas.Clear(new DrawingColor(.25f, .5f, .75f));
            canvas.BlendMode = modes[i];
            canvas.FillRect(new DrawingRect(0, 0, 1, 1), DrawingBrush.Solid(new DrawingColor(.8f, .2f, .1f, .5f)));
            Assert.InRange(target.Image.Buffer.Span[3], (byte)Math.Max(0, expectedAlpha[i] - 1), (byte)Math.Min(255, expectedAlpha[i] + 1));
        }
    }

    [Fact]
    public void ImageBrushAndDrawImageUseConfiguredSamplingMode()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingImage source = new(2, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }.CopyTo(source.Buffer.Span);
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(2, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.SamplingMode = DrawingSamplingMode.Nearest;
        canvas.DrawImage(source, new DrawingRect(0, 0, 2, 1), new DrawingRect(0, 0, 2, 1));

        Assert.Equal(255, target.Image.Buffer.Span[0]);
        Assert.Equal(255, target.Image.Buffer.Span[6]);
    }

    [Fact]
    public void SelfAliasingImageBrushMatchesDrawImageSnapshotSemantics()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget imageBrushTarget = (SoftwareDrawingTarget)device.CreateTarget(4, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        using SoftwareDrawingTarget drawImageTarget = (SoftwareDrawingTarget)device.CreateTarget(4, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        byte[] initial = [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255];
        initial.CopyTo(imageBrushTarget.Image.Buffer.Span);
        initial.CopyTo(drawImageTarget.Image.Buffer.Span);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(imageBrushTarget))
        {
            canvas.SamplingMode = DrawingSamplingMode.Nearest;
            canvas.FillRect(new DrawingRect(1, 0, 3, 1),
                DrawingBrush.Image(imageBrushTarget.Image, Matrix3x2.CreateTranslation(1, 0)));
        }
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(drawImageTarget))
        {
            canvas.SamplingMode = DrawingSamplingMode.Nearest;
            canvas.DrawImage(drawImageTarget.Image, new DrawingRect(0, 0, 3, 1), new DrawingRect(1, 0, 3, 1));
        }

        Assert.Equal(drawImageTarget.Image.Buffer.ToArray(), imageBrushTarget.Image.Buffer.ToArray());
    }

    [Fact]
    public void BilinearSamplingDoesNotBleedTransparentNeighborColor()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingImage source = new(2, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        new byte[] { 255, 0, 0, 255, 0, 0, 255, 0 }.CopyTo(source.Buffer.Span);
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(4, 1);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.SamplingMode = DrawingSamplingMode.Linear;

        canvas.DrawImage(source, new DrawingRect(0, 0, 2, 1), new DrawingRect(0, 0, 4, 1));

        Assert.True(target.Image.Buffer.Span[4] > 0);
        Assert.Equal(0, target.Image.Buffer.Span[6]);
    }

    [Fact]
    public void ImageBrushSupportsRepeatAndMirrorExtension()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingImage source = new(2, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }.CopyTo(source.Buffer.Span);
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(4, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.SamplingMode = DrawingSamplingMode.Nearest;
        canvas.FillRect(new DrawingRect(0, 0, 4, 1), DrawingBrush.Image(source, Matrix3x2.Identity, DrawingExtendMode.Mirror));

        Assert.Equal(255, target.Image.Buffer.Span[0]);
        Assert.Equal(255, target.Image.Buffer.Span[6]);
        Assert.Equal(255, target.Image.Buffer.Span[10]);
        Assert.Equal(255, target.Image.Buffer.Span[12]);
        Assert.Equal(0, target.Image.Buffer.Span[14]);
    }

    [Fact]
    public void LayerAlphaAndLuminanceMasksModulateGroupAlpha()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(1, 1);
        using SoftwareDrawingImage mask = new(1, 1, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        new byte[] { 0, 255, 0, 128 }.CopyTo(mask.Buffer.Span);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.PushLayer(new DrawingLayerDesc(mask: mask, maskMode: DrawingMaskMode.Alpha));
        canvas.FillRect(new DrawingRect(0, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
        canvas.PopLayer();
        Assert.InRange(target.Image.Buffer.Span[3], (byte)126, (byte)129);

        canvas.Clear(DrawingColor.Transparent);
        canvas.PushLayer(new DrawingLayerDesc(mask: mask, maskMode: DrawingMaskMode.Luminance));
        canvas.FillRect(new DrawingRect(0, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
        canvas.PopLayer();
        Assert.InRange(target.Image.Buffer.Span[3], (byte)179, (byte)184);
    }

    [Fact]
    public void DisplayListReplayAllocatesNothingAfterWarmup()
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(8, 8);
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        DrawingDisplayList list = new DrawingDisplayListBuilder()
            .FillRect(new DrawingRect(1, 1, 4, 4), DrawingBrush.Solid(DrawingColor.CornflowerBlue))
            .Build();
        canvas.DrawDisplayList(list);
        canvas.DrawDisplayList(list);
        long start = GC.GetAllocatedBytesForCurrentThread();

        canvas.DrawDisplayList(list);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - start);
    }
}
