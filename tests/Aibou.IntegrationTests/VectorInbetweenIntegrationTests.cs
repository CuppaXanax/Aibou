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
            .SetVisibility("shape", 0, 5)
            .Bake();
        VectorMovie movie = new([symbol]);
        using SoftwareDrawingDevice device = new();
        using IDrawingTarget rawTarget = device.CreateTarget(20, 12);
        SoftwareDrawingTarget target = Assert.IsType<SoftwareDrawingTarget>(rawTarget);

        DrawFrame(device, target, movie, 0);
        Assert.True(Pixel(target, 4, 4).R > 240);
        Assert.Equal(0, Pixel(target, 14, 5).B);

        DrawFrame(device, target, movie, 2);
        Assert.InRange(Pixel(target, 4, 4).R, (byte)110, (byte)145);
        Assert.InRange(Pixel(target, 14, 5).B, (byte)110, (byte)145);

        DrawFrame(device, target, movie, 3);
        Assert.Equal(0, Pixel(target, 4, 4).A);
        Assert.True(Pixel(target, 14, 5).B > 240);
    }

    private static void DrawFrame(SoftwareDrawingDevice device, SoftwareDrawingTarget target, VectorMovie movie, int frame)
    {
        using SoftwareDrawingCanvas canvas = device.BeginDraw(target);
        canvas.Clear(DrawingColor.Transparent);
        movie.Draw("crossfade", canvas, frame / 4f);
    }

    private static (byte R, byte G, byte B, byte A) Pixel(SoftwareDrawingTarget target, int x, int y)
    {
        ReadOnlySpan<byte> pixels = target.Image.Buffer.Span;
        int offset = (y * target.Width + x) * 4;
        return (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
    }
}
