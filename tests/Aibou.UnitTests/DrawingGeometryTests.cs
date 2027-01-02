using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class DrawingGeometryTests
{
    [Fact]
    public void ReusableFillCoversBothHalvesWhenLastLineReturnsToStart()
    {
        var path = new DrawingPathBuilder().MoveTo(Vector2.Zero).LineTo(new(300, 0))
            .LineTo(new(300, 20)).LineTo(new(0, 20)).LineTo(Vector2.Zero).Close().Build();
        List<Vector2> vertices = [];
        List<int> indices = [];
        DrawingPathTessellator.TessellateFill(path, vertices, indices);
        Assert.Equal(6000f, TriangleArea(new DrawingMesh2D([.. vertices], [.. indices])));
    }

    [Fact]
    public void CurvesAndArcsFlattenAndMeasure()
    {
        DrawingPath path = new DrawingPathBuilder()
            .MoveTo(Vector2.Zero)
            .QuadTo(new Vector2(5, 10), new Vector2(10, 0))
            .CubicTo(new Vector2(12, -5), new Vector2(18, -5), new Vector2(20, 0))
            .ArcTo(new Vector2(30, 0), 5, 5, clockwise: true)
            .Build();
        DrawingContour contour = Assert.Single(DrawingPathFlattener.Flatten(path, 0.1f));
        Assert.True(contour.Span.Length > 10);
        Assert.True(path.Bounds.Width >= 30);
        DrawingPathMeasurer measurer = new(path, 0.1f);
        Assert.True(measurer.TotalLength > 30);
        Assert.True(measurer.SampleAtNormalized(.5f, out Vector2 position, out Vector2 tangent));
        Assert.True(float.IsFinite(position.X) && MathF.Abs(tangent.Length() - 1) < 1e-4f);
        DrawingPath trim = measurer.Trim(5, 12);
        Assert.InRange(new DrawingPathMeasurer(trim).TotalLength, 6.8f, 7.2f);
    }

    [Fact]
    public void FillAndStrokeHitTestingRespectRulesAndStyle()
    {
        DrawingPath sameWinding = new DrawingPathBuilder().AddRect(new(0, 0, 20, 20)).AddRect(new(5, 5, 10, 10)).Build();
        DrawingPath evenOdd = new DrawingPathBuilder { FillRule = DrawingFillRule.EvenOdd }.AddRect(new(0, 0, 20, 20)).AddRect(new(5, 5, 10, 10)).Build();
        Assert.True(DrawingPathHitTester.HitTestFill(sameWinding, new(10, 10)));
        Assert.False(DrawingPathHitTester.HitTestFill(evenOdd, new(10, 10)));
        DrawingPath reverseInner = new DrawingPathBuilder().AddRect(new(0, 0, 20, 20))
            .MoveTo(new(5, 5)).LineTo(new(5, 15)).LineTo(new(15, 15)).LineTo(new(15, 5)).Close().Build();
        Assert.False(DrawingPathHitTester.HitTestFill(reverseInner, new(10, 10)));

        DrawingPath line = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(10, 0)]);
        DrawingStrokeStyle butt = new(2, DrawingLineCap.Butt);
        DrawingStrokeStyle round = new(2, DrawingLineCap.Round);
        Assert.False(DrawingPathHitTester.HitTestStroke(line, new(-.8f, 0), butt));
        Assert.True(DrawingPathHitTester.HitTestStroke(line, new(-.8f, 0), round));
        Assert.False(DrawingPathHitTester.HitTestStroke(line, new(5, 2), round));
    }

    [Fact]
    public void TessellationSupportsConcavityHolesAndStrokeFeatures()
    {
        DrawingPath concave = DrawingPath.CreatePolygon([new(0, 0), new(8, 0), new(8, 3), new(3, 3), new(3, 8), new(0, 8)]);
        DrawingMesh2D concaveMesh = DrawingPathTessellator.TessellateFill(concave);
        Assert.Equal(12, concaveMesh.Indices.Length);
        DrawingPath donut = new DrawingPathBuilder { FillRule = DrawingFillRule.EvenOdd }
            .AddRect(new(0, 0, 10, 10)).AddRect(new(2, 2, 6, 6)).Build();
        DrawingMesh2D donutMesh = DrawingPathTessellator.TessellateFill(donut);
        Assert.InRange(TriangleArea(donutMesh), 63.9f, 64.1f);
        List<Vector2> reusedVertices = [];
        List<int> reusedIndices = [];
        DrawingPathTessellator.TessellateFill(donut, reusedVertices, reusedIndices);
        Assert.Equal(donutMesh.Vertices.Length, reusedVertices.Count);
        Assert.Equal(donutMesh.Indices.Length, reusedIndices.Count);

        DrawingPath turn = DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(5, 0), new Vector2(5, 5)]);
        DrawingMesh2D butt = DrawingPathTessellator.TessellateStroke(turn, new DrawingStrokeStyle(2));
        DrawingMesh2D round = DrawingPathTessellator.TessellateStroke(turn, new DrawingStrokeStyle(2, DrawingLineCap.Round, DrawingLineJoin.Round));
        DrawingMesh2D dashed = DrawingPathTessellator.TessellateStroke(turn, new DrawingStrokeStyle(2, dashPattern: [2, 2]));
        Assert.True(round.Indices.Length > butt.Indices.Length);
        Assert.True(dashed.Indices.Length > butt.Indices.Length);
    }

    [Fact]
    public void BooleanOperationsReturnExpectedAreas()
    {
        DrawingPath a = DrawingPath.CreateRect(new(0, 0, 10, 10));
        DrawingPath b = DrawingPath.CreateRect(new(5, 0, 10, 10));
        DrawingPath union = DrawingPathBoolean.Combine(a, b, DrawingBooleanOp.Union);
        DrawingPath intersection = DrawingPathBoolean.Combine(a, b, DrawingBooleanOp.Intersection);
        DrawingPath difference = DrawingPathBoolean.Combine(a, b, DrawingBooleanOp.Difference);
        DrawingPath xor = DrawingPathBoolean.Combine(a, b, DrawingBooleanOp.ExclusiveOr);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(union)), 149.9f, 150.1f);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(intersection)), 49.9f, 50.1f);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(difference)), 49.9f, 50.1f);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(xor)), 99.9f, 100.1f);
        Assert.True(DrawingPathHitTester.HitTestFill(union, new(2, 5)));
        Assert.False(DrawingPathHitTester.HitTestFill(intersection, new(2, 5)));
        DrawingPath donut = DrawingPathBoolean.Combine(DrawingPath.CreateRect(new(0, 0, 10, 10)), DrawingPath.CreateRect(new(2, 2, 6, 6)), DrawingBooleanOp.Difference);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(donut)), 63.9f, 64.1f);
        Assert.False(DrawingPathHitTester.HitTestFill(donut, new(5, 5)));
    }

    [Fact]
    public void ColorConversionsHandleAlphaAndSrgb()
    {
        DrawingColor source = new(.8f, .4f, .2f, .5f);
        DrawingColor premultiplied = source.ToPremultiplied();
        Assert.Equal(.4f, premultiplied.R, 5);
        Assert.Equal(source, premultiplied.ToStraight());
        uint packedStraight = source.ToRgba8Straight();
        DrawingColor straight = DrawingColor.FromRgba8Straight(packedStraight);
        Assert.InRange(MathF.Abs(straight.R - source.R), 0, .002f);
        Assert.InRange(MathF.Abs(straight.G - source.G), 0, .002f);
        uint packedPremultiplied = source.ToRgba8Premultiplied();
        DrawingColor decoded = DrawingColor.FromRgba8Premultiplied(packedPremultiplied);
        Assert.InRange(MathF.Abs(decoded.G - source.G), 0, .005f);
        Assert.Equal(0, DrawingColor.SrgbToLinear(0), 6);
        Assert.Equal(0.0031308f, DrawingColor.LinearToSrgb(0.00024232198f), 5);
        Assert.Equal(0xFF0000FFu, DrawingColor.Red.ToRgba8Straight());
    }

    [Fact]
    [UnconditionalSuppressMessage("Aot", "IL3050", Justification = "DispatchProxy is used only by this JIT-based test to record drawing calls.")]
    public void DisplayListRecordsAndReplaysCommands()
    {
        DrawingBrush brush = DrawingBrush.Solid(DrawingColor.CornflowerBlue);
        DrawingDisplayList list = new DrawingDisplayListBuilder()
            .FillRect(new(1, 2, 3, 4), brush)
            .FillPath(DrawingPath.CreateRect(new(5, 6, 2, 2)), brush)
            .Build();
        Assert.Equal(2, list.CommandCount);
        Assert.Equal(new DrawingRect(1, 2, 6, 6), list.Bounds);
        using IDrawingCanvas canvas = DispatchProxy.Create<IDrawingCanvas, CanvasProbe>();
        list.Replay(canvas, Matrix3x2.CreateTranslation(3, 0), .5f);
        CanvasProbe probe = (CanvasProbe)(object)canvas;
        Assert.Equal(2, probe.DrawCount);
        Assert.Equal(1, probe.SaveCount);
        Assert.Equal(1, probe.RestoreCount);
    }

    [Fact]
    public void ReusablePolygonTessellationHasZeroSteadyStateAllocations()
    {
        DrawingPath path = DrawingPath.CreateRect(new(0, 0, 10, 10));
        List<Vector2> vertices = [];
        List<int> indices = [];
        Action tessellate = () =>
        {
            vertices.Clear();
            indices.Clear();
            DrawingPathTessellator.TessellateFill(path, vertices, indices);
        };
        AllocationGate.AssertZeroAllocation(tessellate, warmupFrames: 5, measuredFrames: 20);
    }

    [Fact]
    public void DashedCurvedPolylineCarriesDashAcrossShortSegments()
    {
        List<Vector2> points = [];
        for (int i = 0; i <= 100; i++)
        {
            float x = i * .2f;
            points.Add(new(x, MathF.Sin(x * .5f) * .5f));
        }
        DrawingMesh2D mesh = DrawingPathTessellator.TessellateStroke(
            DrawingPath.CreatePolyline(points.ToArray()),
            new DrawingStrokeStyle(2, DrawingLineCap.Butt, DrawingLineJoin.Miter, dashPattern: [3, 2]));
        Assert.InRange(TriangleArea(mesh), 20, 32);
    }

    [Fact]
    public void CurvedBooleanUnionUsesItsFlattenedContours()
    {
        DrawingPath first = DrawingPath.CreateCircle(Vector2.Zero, 10);
        DrawingPath second = DrawingPath.CreateCircle(new(8, 0), 10);
        DrawingPath union = DrawingPathBoolean.Combine(first, second, DrawingBooleanOp.Union, .1f);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(union)), 460, 480);
        Assert.True(DrawingPathHitTester.HitTestFill(union, new(4, 0)));
        Assert.False(DrawingPathHitTester.HitTestFill(union, new(30, 0)));
    }

    [Fact]
    public void BooleanUnionSplitsTJunctions()
    {
        DrawingPath rectangle = DrawingPath.CreateRect(new(0, 0, 10, 10));
        DrawingPath triangle = DrawingPath.CreatePolygon([new(10, 4), new(14, 5), new(10, 6)]);
        DrawingPath union = DrawingPathBoolean.Combine(rectangle, triangle, DrawingBooleanOp.Union);
        Assert.InRange(TriangleArea(DrawingPathTessellator.TessellateFill(union)), 103.9f, 104.1f);
    }

    [Fact]
    public void BooleanIntersectionChainsVerticesAtLargeCoordinates()
    {
        Matrix3x2 transformA = Matrix3x2.CreateRotation(.31f) * Matrix3x2.CreateTranslation(3000, 3000);
        Matrix3x2 transformB = Matrix3x2.CreateRotation(-.27f) * Matrix3x2.CreateTranslation(3002, 3000);
        DrawingPath first = DrawingPath.CreateRect(new(-8, -5, 16, 10)).Transform(transformA);
        DrawingPath second = DrawingPath.CreateRect(new(-8, -5, 16, 10)).Transform(transformB);
        Assert.True(DrawingPathHitTester.HitTestFill(first, new(3000, 3000)));
        Assert.True(DrawingPathHitTester.HitTestFill(second, new(3000, 3000)));
        DrawingPath intersection = DrawingPathBoolean.Combine(first, second, DrawingBooleanOp.Intersection);
        float area = TriangleArea(DrawingPathTessellator.TessellateFill(intersection));
        Assert.True(area is >= 90 and <= 150, $"area={area}, bounds={intersection.Bounds}, contours={intersection.Contours.Length}");
        Assert.True(DrawingPathHitTester.HitTestFill(intersection, new(3000, 3000)));
    }

    [Fact]
    public void MultiHoleFillIsIndependentOfContourOrder()
    {
        DrawingPath firstOrder = new DrawingPathBuilder { FillRule = DrawingFillRule.EvenOdd }
            .AddRect(new(0, 0, 100, 100)).AddRect(new(15, 20, 20, 25)).AddRect(new(60, 55, 25, 30)).Build();
        DrawingPath reverseOrder = new DrawingPathBuilder { FillRule = DrawingFillRule.EvenOdd }
            .AddRect(new(0, 0, 100, 100)).AddRect(new(60, 55, 25, 30)).AddRect(new(15, 20, 20, 25)).Build();
        float firstArea = TriangleArea(DrawingPathTessellator.TessellateFill(firstOrder));
        float reverseArea = TriangleArea(DrawingPathTessellator.TessellateFill(reverseOrder));
        Assert.InRange(firstArea, 8749.9f, 8750.1f);
        Assert.InRange(reverseArea, 8749.9f, 8750.1f);
    }

    [Fact]
    public void NonZeroFillHandlesIslandsAndSameDirectionNesting()
    {
        DrawingPath path = new DrawingPathBuilder()
            .AddRect(new(40, 40, 20, 20))
            .MoveTo(new(20, 20)).LineTo(new(20, 80)).LineTo(new(80, 80)).LineTo(new(80, 20)).Close()
            .AddRect(new(0, 0, 100, 100))
            .AddRect(new(45, 45, 10, 10))
            .Build();
        DrawingMesh2D mesh = DrawingPathTessellator.TessellateFill(path);
        Assert.InRange(TriangleArea(mesh), 6799.9f, 6800.1f);
        Assert.True(DrawingPathHitTester.HitTestFill(path, new(50, 50)));
    }

    [Fact]
    public void ClosedStrokeDoesNotApplySquareCapsAtCurveSubsegments()
    {
        const float radius = 10;
        DrawingMesh2D mesh = DrawingPathTessellator.TessellateStroke(
            DrawingPath.CreateCircle(Vector2.Zero, radius),
            new DrawingStrokeStyle(4, DrawingLineCap.Square));
        float maximumRadius = mesh.Vertices.Max(point => point.Length());
        Assert.InRange(maximumRadius, 11.9f, 12.2f);
    }

    [Fact]
    public void DisplayListReplayIsAllocationFreeAndValueTypesCompareByValue()
    {
        DrawingDisplayList list = new DrawingDisplayListBuilder()
            .Translate(3, 4)
            .FillRect(new(1, 2, 3, 4), DrawingBrush.Solid(DrawingColor.CornflowerBlue))
            .Build();
        using CanvasProbe.NoAllocationCanvas canvas = new();
        AllocationGate.AssertZeroAllocation(() => list.Replay(canvas), warmupFrames: 5, measuredFrames: 20);
        DrawingColor expected = DrawingColor.FromRgba8Straight(0x6495EDFFu).SrgbToLinear();
        Assert.Equal(expected, DrawingColor.CornflowerBlue);
        Assert.True(new DrawingRect(1, 2, 3, 4) == new DrawingRect(1, 2, 3, 4));
        Assert.True(DrawingColorMatrix.Identity == DrawingColorMatrix.Identity);
        Assert.Equal(new DrawingRect(4, 6, 3, 4), list.Bounds);
    }

    private static float TriangleArea(DrawingMesh2D mesh)
    {
        float area = 0;
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            Vector2 a = mesh.Vertices[mesh.Indices[i]], b = mesh.Vertices[mesh.Indices[i + 1]], c = mesh.Vertices[mesh.Indices[i + 2]];
            area += MathF.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) / 2;
        }
        return area;
    }

    public class CanvasProbe : DispatchProxy
    {
        public int DrawCount { get; private set; }
        public int SaveCount { get; private set; }
        public int RestoreCount { get; private set; }
        public int ClipRectCount { get; private set; }
        public int ClipPathCount { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name is "FillRect" or "FillPath")
            {
                DrawCount++;
            }

            if (targetMethod?.Name == "Save")
            {
                SaveCount++;
            }

            if (targetMethod?.Name == "Restore")
            {
                RestoreCount++;
            }

            if (targetMethod?.Name == "ClipRect")
            {
                ClipRectCount++;
            }

            if (targetMethod?.Name == "ClipPath")
            {
                ClipPathCount++;
            }

            if (targetMethod?.Name == "get_Opacity")
            {
                return 1f;
            }

            return null;
        }

        public sealed class NoAllocationCanvas : IDrawingCanvas
        {
            private readonly Matrix3x2[] _transformStack = new Matrix3x2[16];
            private Matrix3x2 _transform = Matrix3x2.Identity;
            private int _transformStackDepth;
            public float Opacity { get; set; }
            public DrawingRect LastFillPathBounds { get; private set; }
            public DrawingRect LastStrokePathBounds { get; private set; }
            public DrawingBrush? LastFillBrush { get; private set; }
            public DrawingBrush? LastStrokeBrush { get; private set; }
            public int FillPathCount { get; private set; }
            public int StrokePathCount { get; private set; }
            public int ImageDrawCount { get; private set; }
            public float LastDashOffset { get; private set; }
            public Matrix3x2 FirstGlyphTransform { get; private set; }
            public Matrix3x2 LastAppliedTransform { get; private set; }
            public DrawingBlendMode BlendMode { get; set; }
            public DrawingAntialiasMode AntialiasMode { get; set; }
            public DrawingSamplingMode SamplingMode { get; set; }
            public void Save() => _transformStack[_transformStackDepth++] = _transform;
            public void Restore() => _transform = _transformStack[--_transformStackDepth];
            public void Translate(float x, float y) { }
            public void Rotate(float radians) { }
            public void Scale(float x, float y) { }
            public void Skew(float xRadians, float yRadians) { }
            public void SetTransform(Matrix3x2 transform) => _transform = transform;
            public void Transform(Matrix3x2 transform)
            {
                _transform *= transform;
                LastAppliedTransform = transform;
            }
            public void ClipRect(DrawingRect rect) { }
            public void ClipPath(DrawingPath path) { }
            public void PushLayer(in DrawingLayerDesc description) { }
            public void PopLayer() { }
            public void Clear(DrawingColor color) { }
            public void FillRect(DrawingRect rect, DrawingBrush brush) { }
            public void StrokeRect(DrawingRect rect, DrawingBrush brush, in DrawingStrokeStyle style) { }
            public void FillRoundedRect(DrawingRoundedRect rect, DrawingBrush brush) { }
            public void StrokeRoundedRect(DrawingRoundedRect rect, DrawingBrush brush, in DrawingStrokeStyle style) { }
            public void FillEllipse(DrawingEllipse ellipse, DrawingBrush brush) { }
            public void StrokeEllipse(DrawingEllipse ellipse, DrawingBrush brush, in DrawingStrokeStyle style) { }
            public void DrawLine(Vector2 start, Vector2 end, DrawingBrush brush, in DrawingStrokeStyle style) { }
            public void FillPath(DrawingPath path, DrawingBrush brush)
            {
                LastFillPathBounds = path.Bounds;
                LastFillBrush = brush;
                FillPathCount++;
            }
            public void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style)
            {
                LastStrokePathBounds = path.Bounds;
                LastDashOffset = style.DashOffset;
                LastStrokeBrush = brush;
                StrokePathCount++;
            }
            public void DrawImage(IDrawingImage image, DrawingRect source, DrawingRect destination, float opacity = 1) =>
                ImageDrawCount++;
            public void DrawGlyphRun(DrawingGlyphRun glyphRun, Vector2 origin, DrawingBrush brush)
            {
                if (!glyphRun.Glyphs.IsEmpty && glyphRun.Glyphs.Span[0].GlyphId == 65)
                {
                    FirstGlyphTransform = _transform;
                }
            }
            public void DrawDisplayList(DrawingDisplayList displayList) { }
            public void Dispose() { }
        }
    }
}
