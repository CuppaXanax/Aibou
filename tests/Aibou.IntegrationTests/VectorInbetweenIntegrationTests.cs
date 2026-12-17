using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VectorInbetweenIntegrationTests
{
    [Fact]
    public void BakedTopologyCrossfadeRendersThroughExistingVectorMoviePlayback()
    {
        DrawingPath outgoing = DrawingPath.CreateRect(new(2, 2, 6, 6));
        DrawingPath incoming = DrawingPath.CreateCircle(new(14, 5), 3);
        VectorSymbol symbol = new VectorInbetweenBuilder("crossfade", 20, 12, 4, 5)
            .AddTopologyTransition("shape", outgoing, incoming,
                DrawingBrush.Solid(DrawingColor.Red), DrawingBrush.Solid(DrawingColor.Blue),
                startFrame: 1, durationFrames: 2)
            .SetVisibility("shape", visibleFromFrame: 2, visibleUntilFrameExclusive: 4)
            .Bake();
        VectorMovie movie = new([symbol]);
        using SoftwareDrawingDevice device = new();
        using IDrawingTarget rawTarget = device.CreateTarget(20, 12);
        SoftwareDrawingTarget target = Assert.IsType<SoftwareDrawingTarget>(rawTarget);

        DrawFrame(device, target, movie, 0, "crossfade");
        Assert.Equal(0, Pixel(target, 4, 4).A);
        Assert.Equal(0, Pixel(target, 14, 5).A);
        DrawFrame(device, target, movie, 1, "crossfade");
        Assert.Equal(0, Pixel(target, 4, 4).A);

        DrawFrame(device, target, movie, 2, "crossfade");
        Assert.InRange(Pixel(target, 4, 4).R, (byte)110, (byte)145);
        Assert.InRange(Pixel(target, 14, 5).B, (byte)110, (byte)145);

        DrawFrame(device, target, movie, 3, "crossfade");
        Assert.Equal(0, Pixel(target, 4, 4).A);
        Assert.True(Pixel(target, 14, 5).B > 240);
        DrawFrame(device, target, movie, 4, "crossfade");
        Assert.Equal(0, Pixel(target, 14, 5).A);
    }

    [Fact]
    public void RestrictedVisibilityRevealsAnOpaqueMorphingContourWithoutCrossfade()
    {
        DrawingPath narrow = DrawingPath.CreateRect(new(2, 2, 2, 8));
        DrawingPath wide = DrawingPath.CreateRect(new(2, 2, 14, 8));
        VectorSymbol symbol = new VectorInbetweenBuilder("reveal", 20, 12, 4, 5)
            .AddContour("wipe", narrow, wide, DrawingBrush.Solid(DrawingColor.White), startFrame: 0, endFrame: 4)
            .SetVisibility("wipe", visibleFromFrame: 1, visibleUntilFrameExclusive: 4)
            .Bake();
        VectorMovie movie = new([symbol]);
        using SoftwareDrawingDevice device = new();
        using IDrawingTarget rawTarget = device.CreateTarget(20, 12);
        SoftwareDrawingTarget target = Assert.IsType<SoftwareDrawingTarget>(rawTarget);

        DrawFrame(device, target, movie, 0, "reveal");
        Assert.Equal(0, Pixel(target, 4, 4).A);
        DrawFrame(device, target, movie, 1, "reveal");
        Assert.Equal(255, Pixel(target, 4, 4).A);
        Assert.Equal(0, Pixel(target, 10, 4).A);
        DrawFrame(device, target, movie, 3, "reveal");
        Assert.Equal(255, Pixel(target, 10, 4).A);
        Assert.Equal(255, Pixel(target, 4, 4).A);
        DrawFrame(device, target, movie, 4, "reveal");
        Assert.Equal(0, Pixel(target, 10, 4).A);
    }

    private static void DrawFrame(SoftwareDrawingDevice device, SoftwareDrawingTarget target, VectorMovie movie,
        int frame, string symbolName)
    {
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.Clear(DrawingColor.Transparent);
        movie.Draw(symbolName, canvas, frame / 4f);
    }

    private static (byte R, byte G, byte B, byte A) Pixel(SoftwareDrawingTarget target, int x, int y)
    {
        ReadOnlySpan<byte> pixels = target.Image.Buffer.Span;
        int offset = (y * target.Width + x) * 4;
        return (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
    }
}
