using System.Security.Cryptography;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VectorAnimationRasterTests
{
    [Fact]
    public void SvgHexColorsDecodeFromSrgbIntoLinearDrawingColor()
    {
        const string svg = "<svg width=\"2\" height=\"2\"><path fill=\"#808080\" d=\"M0 0 H2 V2 H0 Z\"/></svg>";
        VectorSymbol symbol = VectorSvgImporter.Import(svg);
        VectorMovie movie = new([symbol]);
        using SoftwareDrawingDevice device = new();
        using IDrawingTarget target = device.CreateTarget(2, 2);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            movie.Draw(symbol.Name, canvas, 0);
        }

        ReadOnlySpan<byte> pixel = ((SoftwareDrawingTarget)target).Image.Buffer.Span[..4];
        Assert.Equal((byte)55, pixel[0]);
        Assert.Equal((byte)55, pixel[1]);
        Assert.Equal((byte)55, pixel[2]);
        Assert.Equal(byte.MaxValue, pixel[3]);
    }

    [Fact]
    public void GoldenPathSvgRendersRealRasterAndParallaxChangesPixels()
    {
        string svg = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "GoldenPath.svg"));
        VectorSymbol imported = VectorSvgImporter.Import(svg, "golden");
        BasicDrawingTextShaper shaper = new();
        DrawingGlyphRun title = shaper.Shape("VECTOR".AsSpan(),
            new DrawingTextStyle(new VectorBuiltinFontFace(), 8, DrawingColor.White));
        imported.Add(new VectorTextElement(title, DrawingBrush.Solid(DrawingColor.White),
            new Aibou.Animation.Vector.VectorTransform2D(new System.Numerics.Vector2(5, 8), 0, System.Numerics.Vector2.One)));
        List<int> firedScripts = [];
        VectorSymbol scene = new VectorSymbol("scene", imported.Width, imported.Height, framesPerSecond: 24, frameCount: 24)
            .Add(new VectorSymbolInstance(imported, VectorTransform2D.Identity) { Name = "artwork" })
            .Animate(new VectorTransformTrack("artwork",
            [
                new VectorTransformKeyframe(0, VectorTransform2D.Identity),
                new VectorTransformKeyframe(1, new(new System.Numerics.Vector2(4, 0), 0, System.Numerics.Vector2.One))
            ]))
            .OnFrame(12, context => firedScripts.Add(context.Frame));
        VectorMovie movie = new([scene]);
        movie.DispatchScripts("scene", 0, .5f);
        Assert.Equal([12], firedScripts);
        using SoftwareDrawingDevice device = new();
        using IDrawingTarget target = device.CreateTarget(96, 64);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(new DrawingColor(.02f, .03f, .08f));
            movie.Draw("scene", canvas, .5f, new System.Numerics.Vector2(8, 0));
        }

        byte[] first = ((SoftwareDrawingTarget)target).Image.Buffer.ToArray();
        Assert.Contains(first, value => value != 0);
        Assert.Contains((byte)255, first.Where((value, index) => index % 4 == 3));

        using IDrawingTarget shiftedTarget = device.CreateTarget(96, 64);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(shiftedTarget))
        {
            canvas.Clear(new DrawingColor(.02f, .03f, .08f));
            movie.Draw("scene", canvas, .5f, new System.Numerics.Vector2(12, 0));
        }

        byte[] shifted = ((SoftwareDrawingTarget)shiftedTarget).Image.Buffer.ToArray();
        Assert.NotEqual(Convert.ToHexString(SHA256.HashData(first)), Convert.ToHexString(SHA256.HashData(shifted)));
    }
}
