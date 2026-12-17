using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VectorInbetweenTests
{
    [Fact]
    public void NamedLandmarksConstrainResampledTopology()
    {
        DrawingPath start = new DrawingPathBuilder()
            .MoveTo(new Vector2(0, 0))
            .LineTo(new Vector2(10, 0))
            .LineTo(new Vector2(10, 10))
            .Close()
            .Build();
        DrawingPath end = new DrawingPathBuilder()
            .MoveTo(new Vector2(2, 2))
            .CubicTo(new Vector2(5, -2), new Vector2(12, 4), new Vector2(14, 12))
            .LineTo(new Vector2(2, 12))
            .Close()
            .Build();
        DrawingBrush fill = DrawingBrush.Solid(DrawingColor.White);
        VectorSymbol symbol = new VectorInbetweenBuilder("landmarks", 24, 24, 12, 13)
            .AddContour("body", start, end, fill, samplesPerLandmarkSpan: 4)
            .AddLandmark("body", "notch", .5f, .3f)
            .Bake();

        VectorPathElement element = Assert.IsType<VectorPathElement>(Assert.Single(symbol.Elements));
        VectorPathMorph morph = Assert.IsType<VectorPathMorph>(element.Morph);
        DrawingPathMeasurer source = new(start);
        DrawingPathMeasurer target = new(end);
        Assert.True(source.SampleAtNormalized(.5f, out Vector2 sourceNotch, out _));
        Assert.True(target.SampleAtNormalized(.3f, out Vector2 targetNotch, out _));
        Assert.Equal(sourceNotch, morph.Sample(0).Points.Span[4]);
        Assert.Equal(targetNotch, morph.Sample(1).Points.Span[4]);
        Assert.Equal(start.FillRule, morph.Sample(0).FillRule);
    }
    [Fact]
    public void ContourSplitterSupportsPartialContourTweens()
    {
        DrawingPath source = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 10)]);
        DrawingPath[] pieces = VectorContourSplitter.Split(source, [.5f]);

        Assert.Equal(2, pieces.Length);
        Assert.InRange(new DrawingPathMeasurer(pieces[0]).TotalLength, 9.99f, 10.01f);
        Assert.InRange(new DrawingPathMeasurer(pieces[1]).TotalLength, 9.99f, 10.01f);
        Assert.Equal(new Vector2(10, 0), pieces[0].Points.Span[^1]);
        Assert.Throws<ArgumentException>(() => VectorContourSplitter.Split(source, [.5f, .4f]));

        DrawingPath target = DrawingPath.CreatePolyline([new Vector2(0, 10), new Vector2(10, 10), new Vector2(10, 20)]);
        VectorSymbol symbol = new VectorInbetweenBuilder("partial", 24, 24, 4, 5)
            .AddPartialContour("top-half", source, target, .25f, .75f, .25f, .75f,
                DrawingBrush.Solid(DrawingColor.Transparent), startFrame: 0, endFrame: 4,
                stroke: DrawingBrush.Solid(DrawingColor.White), strokeStyle: new DrawingStrokeStyle(1))
            .Bake();

        VectorPathElement element = Assert.IsType<VectorPathElement>(Assert.Single(symbol.Elements));
        Assert.NotNull(element.Morph);
        Assert.InRange(element.Morph!.Sample(.5f).Bounds.Y, 4.99f, 5.01f);
    }

    [Fact]
    public void VisibilityEmergenceDisappearanceAndTopologyChangesBakeToOpacityTracks()
    {
        DrawingPath outgoing = DrawingPath.CreateRect(new(1, 1, 5, 5));
        DrawingPath incoming = DrawingPath.CreateCircle(new Vector2(12, 4), 3);
        DrawingBrush red = DrawingBrush.Solid(DrawingColor.Red);
        DrawingBrush blue = DrawingBrush.Solid(DrawingColor.Blue);
        VectorSymbol symbol = new VectorInbetweenBuilder("visibility", 20, 12, 4, 9)
            .AddTopologyTransition("shape", outgoing, incoming, red, blue, startFrame: 2, durationFrames: 4)
            .SetVisibility("shape", visibleFromFrame: 1, visibleUntilFrameExclusive: 7)
            .AddEmergence("spark", outgoing, red, startFrame: 1, durationFrames: 3)
            .AddDisappearance("dust", incoming, blue, startFrame: 4, durationFrames: 2)
            .Bake();

        Assert.Single(symbol.Tracks, track => track.TargetName == "shape.out");
        Assert.Single(symbol.Tracks, track => track.TargetName == "shape.in");
        Assert.Equal(0, OpacityAt(symbol, "shape.out", 0));
        Assert.Equal(1, OpacityAt(symbol, "shape.out", .25f));
        Assert.Equal(1, OpacityAt(symbol, "shape.out", .5f));
        Assert.Equal(.5f, OpacityAt(symbol, "shape.out", 1));
        Assert.Equal(.5f, OpacityAt(symbol, "shape.in", 1));
        Assert.Equal(0, OpacityAt(symbol, "shape.out", 1.5f));
        Assert.Equal(1, OpacityAt(symbol, "shape.in", 1.5f));
        Assert.Equal(0, OpacityAt(symbol, "shape.in", 1.75f));
        Assert.Equal(0, OpacityAt(symbol, "spark", .25f));
        Assert.Equal(1, OpacityAt(symbol, "spark", 1));
        Assert.Equal(1, OpacityAt(symbol, "dust", 1));
        Assert.Equal(0, OpacityAt(symbol, "dust", 1.5f));
    }

    [Fact]
    public void InbetweenRejectsReversedLandmarksAndDifferentClosure()
    {
        DrawingPath closed = DrawingPath.CreateRect(new(0, 0, 10, 10));
        DrawingPath otherClosed = DrawingPath.CreateRect(new(2, 2, 8, 8));
        DrawingPath open = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(10, 0)]);
        DrawingBrush fill = DrawingBrush.Solid(DrawingColor.White);
        VectorInbetweenBuilder builder = new VectorInbetweenBuilder("invalid-landmarks", 16, 16, 4, 5)
            .AddContour("shape", closed, otherClosed, fill)
            .AddLandmark("shape", "first", .2f, .8f);

        Assert.Throws<ArgumentException>(() => builder.AddLandmark("shape", "second", .8f, .4f));
        Assert.Single(builder.Bake().Elements);
        Assert.Throws<ArgumentException>(() => new VectorInbetweenBuilder("closure", 16, 16, 4, 5)
            .AddContour("shape", closed, open, fill));
    }

    private static float OpacityAt(VectorSymbol symbol, string target, float time)
    {
        float opacity = 1;
        foreach (VectorTransformTrack track in symbol.Tracks)
        {
            if (string.Equals(track.TargetName, target, StringComparison.Ordinal))
            {
                opacity *= track.Sample(time).Opacity;
            }
        }
        return opacity;
    }
}
