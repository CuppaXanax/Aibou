using System.Security.Cryptography;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VectorAnimationRasterTests
{
    [Fact]
    public void SmoothInkReducesMagnifiedCircleErrorWithoutFillingTheHole()
    {
        const int size = 48, scale = 4, width = size * scale;
        static bool Ring(float x, float y) =>
            (x - 24) * (x - 24) + (y - 24) * (y - 24) is >= 225 and < 400;
        byte[] mask = new byte[size * size];
        for (int i = 0; i < mask.Length; i++)
        {
            mask[i] = Ring(i % size + .5f, i / size + .5f) ? (byte)255 : (byte)0;
        }
        using var device = new SoftwareDrawingDevice();
        int Error(DrawingPath path)
        {
            var scaled = path.Transform(System.Numerics.Matrix3x2.CreateScale(scale));
            var restored = VectorSvgImporter.ParsePath(VectorSvgImporter.FormatPath(scaled));
            using var target = (SoftwareDrawingTarget)device.CreateTarget(width, width);
            using (var canvas = device.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                canvas.FillPath(restored, DrawingBrush.Solid(DrawingColor.White));
            }
            int error = 0;
            var pixels = target.Image.Buffer.Span;
            for (int i = 0; i < width * width; i++)
            {
                bool inside = Ring((i % width + .5f) / scale, (i / width + .5f) / scale);
                error += Math.Abs(pixels[i * 4 + 3] - (inside ? 255 : 0));
            }
            return error;
        }
        int exact = Error(VectorRasterTrace.TraceBoundaries(mask, size, size));
        int smooth = Error(VectorRasterTrace.TraceSmoothBoundaries(mask, size, size));
        Assert.True(smooth < exact * .8, $"Smooth error {smooth} vs pixel edges {exact}");
    }

    [Fact]
    public void TracedRasterMaskCanBeAuthoredAndRenderedAsAHolePreservingVectorPath()
    {
        const int width = 7;
        const int height = 7;
        byte[] mask = new byte[width * height];
        for (int y = 1; y < 6; y++)
        {
            for (int x = 1; x < 6; x++)
            {
                if (x != 3 || y != 3)
                {
                    mask[y * width + x] = byte.MaxValue;
                }
            }
        }

        DrawingPath silhouette = VectorRasterTrace.TraceBoundaries(mask, width, height);
        VectorSymbol symbol = new VectorSymbol("traced", width, height)
            .Add(new VectorPathElement(silhouette, DrawingBrush.Solid(DrawingColor.White), VectorTransform2D.Identity));
        VectorMovie movie = new([symbol]);
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(width, height);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            movie.Draw(symbol.Name, canvas, 0);
        }

        ReadOnlySpan<byte> pixels = target.Image.Buffer.Span;
        Assert.Equal(byte.MaxValue, pixels[((height - 1 - 1) * width + 1) * 4 + 3]);
        Assert.Equal(0, pixels[((height - 1 - 3) * width + 3) * 4 + 3]);
    }

    [Theory]
    [InlineData(128, 64)]
    [InlineData(64, 128)]
    public void SvgCoverRasterizesSubunitDetailAtTargetResolution(int width, int height)
    {
        const string svg = """
            <svg width="4" height="4">
              <path fill="#ffffff" data-parallax="0.5" d="M1.96875 0H2.03125V4H1.96875Z"/>
            </svg>
            """;
        var plate = VectorSvgImporter.ImportCover(svg, width, height);
        var movie = new VectorMovie([plate]);
        using var device = new SoftwareDrawingDevice();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(width, height);
        using (var canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            movie.Draw(plate.Name, canvas, 0, new System.Numerics.Vector2(4, 0));
        }
        for (int x = 0; x < width; x++)
        {
            int offset = x - (width / 2 - 2);
            Assert.Equal(offset is -1 or 0 ? 255 : 0, target.Image.Buffer.Span[((height - 1) * width + x) * 4 + 3]);
        }
    }

    [Fact]
    public void RasterCelFollowsTranslatedParentAndCanBeReplacedWithABlank()
    {
        using var photo = new SoftwareDrawingImage(2, 2);
        photo.Buffer.Span.Fill(255);
        var draft = new VectorDocument
        {
            Width = 8, Height = 4,
            Shots = [new() { Id = "cut", Symbol = "parent", Frames = 3 }],
            Symbols =
            [
                new()
                {
                    Id = "parent", Layers = [new()
                    {
                        Id = "stage", Cels = [new() { Id = "actor", Symbol = "child" }],
                        Poses = [new() { Id = "place", X = 6, Y = 1 }]
                    }]
                },
                new()
                {
                    Id = "child", Layers = [new()
                    {
                        Id = "photo", Cels = [new() { Id = "image", Image = "portrait" }, new() { Id = "off", Frame = 2 }],
                        Poses = [new() { Id = "mirror", ScaleX = -1 }]
                    }]
                }
            ]
        };
        var player = new VectorDocumentPlayer(draft, _ => photo);
        using SoftwareDrawingDevice device = new();
        using var target = (SoftwareDrawingTarget)device.CreateTarget(8, 4);
        foreach (int frame in new[] { 1, 2, 0 })
        {
            using (var canvas = device.BeginDraw(target))
            {
                canvas.Clear(DrawingColor.Transparent);
                player.Draw(canvas, "cut", frame);
            }
            ReadOnlySpan<byte> pixels = target.Image.Buffer.Span;
            Assert.Equal(frame == 2 ? 0 : 255, pixels[4 * (8 + 4) + 3]);
            Assert.Equal(0, pixels[4 * (8 + 6) + 3]);
        }
        Assert.False(photo.IsDisposed);
    }

    [Fact]
    public void PublishedExposureSheetsReplayAcrossIndependentDrawingHosts()
    {
        var draft = new VectorDocument
        {
            Width = 8, Height = 8,
            Shots = [new() { Id = "closeup", Symbol = "face", Frames = 5 }],
            Symbols =
            [
                new() { Id = "face", Layers = [new() { Id = "eyes", Cels = [new() { Id = "instance", Symbol = "blink" }] }] },
                new()
                {
                    Id = "blink",
                    Layers = [new()
                    {
                        Id = "lids",
                        Cels = [new() { Id = "open", Path = "M0 0H8V8H0Z", Fill = "#FF0000" }, new() { Id = "closed", Frame = 3 }]
                    }]
                }
            ]
        };
        var json = draft.Serialize();
        for (int host = 0; host < 3; host++)
        {
            using SoftwareDrawingDevice device = new();
            using IDrawingTarget target = device.CreateTarget(8, 8);
            var document = VectorDocument.Deserialize(json);
            var player = new VectorDocumentPlayer(document);
            document.Symbols[1].Layers[0].Cels[1].Frame = 1;
            var edited = new VectorDocumentPlayer(document);
            byte Alpha(VectorDocumentPlayer version, int frame)
            {
                using (var canvas = device.BeginDraw(target))
                {
                    canvas.Clear(DrawingColor.Transparent);
                    version.Draw(canvas, "closeup", frame);
                }
                return ((SoftwareDrawingTarget)target).Image.Buffer.Span[4 * (4 * 8 + 4) + 3];
            }

            Assert.Equal(0, Alpha(player, 4));
            Assert.Equal(255, Alpha(player, 2));
            Assert.Equal(0, Alpha(edited, 2));
            Assert.Equal(255, Alpha(edited, 0));
        }
    }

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
