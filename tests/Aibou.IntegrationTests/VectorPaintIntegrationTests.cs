using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VectorPaintIntegrationTests
{
    [Fact]
    public void RepairedSyntheticInkProducesReusableFlatFillAndDrawnOutline()
    {
        const int width = 7, height = 7;
        byte[] ink = new byte[width * height];
        for (int x = 1; x <= 5; x++)
        {
            ink[width + x] = byte.MaxValue;
            ink[5 * width + x] = byte.MaxValue;
        }
        for (int y = 2; y <= 4; y++)
        {
            ink[y * width + 1] = byte.MaxValue;
            ink[y * width + 5] = byte.MaxValue;
        }
        ink[width + 3] = 0;

        byte[] repaired = new byte[ink.Length];
        VectorInkGapRepair.Repair(ink, width, height, maximumGapPixels: 1, repaired);
        VectorInkRegionMap regions = VectorInkRegionMap.Detect(repaired, width, height);
        Assert.Equal(9, regions.GetRegion(2).PixelCount);
        VectorPaletteFill fills = VectorPaletteFill.Create(regions, [DrawingColor.Red], [-1, 0]);
        DrawingColor[] pixels = new DrawingColor[width * height];
        fills.CopyPixels(pixels);

        DrawingPath centerline = new DrawingPathBuilder().MoveTo(new Vector2(1.5f, 1.5f)).LineTo(new Vector2(5.5f, 1.5f))
            .LineTo(new Vector2(5.5f, 5.5f)).LineTo(new Vector2(1.5f, 5.5f)).Close().Build();
        DrawingPath outline = VectorInkOutline.Create(centerline, [1, 1, 1, 1, 1]);
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(width, height);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    DrawingColor color = pixels[y * width + x];
                    if (color.A > 0)
                    {
                        canvas.FillRect(new DrawingRect(x, y, 1, 1), DrawingBrush.Solid(color));
                    }
                }
            }
            canvas.FillPath(outline, DrawingBrush.Solid(DrawingColor.Black));
        }

        ReadOnlySpan<byte> rendered = target.Image.Buffer.Span;
        Assert.Equal(byte.MaxValue, rendered[(3 * width + 3) * 4]);
        Assert.Equal(byte.MaxValue, rendered[(3 * width + 3) * 4 + 3]);
        Assert.Equal(byte.MaxValue, rendered[(1 * width + 3) * 4 + 3]);
        Assert.Equal((byte)0, rendered[(0 * width + 0) * 4 + 3]);
    }
}
