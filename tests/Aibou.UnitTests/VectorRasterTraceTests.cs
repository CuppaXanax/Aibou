using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VectorRasterTraceTests
{
    [Fact]
    public void BoundaryTraceIsDeterministicAndKeepsRasterHoles()
    {
        const int size = 5;
        byte[] mask = Enumerable.Repeat(byte.MaxValue, size * size).ToArray();
        mask[2 * size + 2] = 0;

        DrawingPath first = VectorRasterTrace.TraceBoundaries(mask, size, size);
        DrawingPath second = VectorRasterTrace.TraceBoundaries(mask, size, size);

        Assert.Equal(DrawingFillRule.EvenOdd, first.FillRule);
        Assert.Equal(new DrawingRect(0, 0, size, size), first.Bounds);
        Assert.Equal(2, first.Contours.Length);
        Assert.All(first.Contours, contour => Assert.True(contour.IsClosed));
        Assert.True(DrawingPathHitTester.HitTestFill(first, new Vector2(.5f, .5f)));
        Assert.False(DrawingPathHitTester.HitTestFill(first, new Vector2(2.5f, 2.5f)));
        Assert.Equal(first.Verbs.Span.ToArray(), second.Verbs.Span.ToArray());
        Assert.Equal(first.Points.Span.ToArray(), second.Points.Span.ToArray());

        DrawingPath simplified = VectorRasterTrace.Simplify(first, .2f);
        Assert.Equal(2, simplified.Contours.Length);
        Assert.False(DrawingPathHitTester.HitTestFill(simplified, new Vector2(2.5f, 2.5f)));
    }

    [Fact]
    public void BoundaryTraceKeepsDiagonalPixelsAsSeparateContours()
    {
        byte[] mask = [byte.MaxValue, 0, 0, byte.MaxValue];

        DrawingPath path = VectorRasterTrace.TraceBoundaries(mask, 2, 2);

        Assert.Equal(2, path.Contours.Length);
        Assert.All(path.Contours, contour => Assert.True(contour.IsClosed));
    }

    [Fact]
    public void CleanupRemovesSmallComponentsAndFillsSmallHoles()
    {
        const int size = 5;
        byte[] mask = new byte[size * size];
        for (int y = 1; y <= 3; y++)
        {
            for (int x = 1; x <= 3; x++)
            {
                if (x != 2 || y != 2)
                {
                    mask[y * size + x] = 127;
                }
            }
        }
        mask[4 * size + 4] = byte.MaxValue;

        byte[] cleaned = VectorRasterTrace.CleanupMask(mask, size, size, minimumComponentPixels: 2, maximumHolePixels: 1);

        Assert.Equal(byte.MaxValue, cleaned[2 * size + 2]);
        Assert.Equal(0, cleaned[4 * size + 4]);
        Assert.Equal(0, mask[2 * size + 2]);
        Assert.Equal(byte.MaxValue, mask[4 * size + 4]);
        Assert.Contains(cleaned, value => value == byte.MaxValue);
        Assert.All(cleaned, value => Assert.True(value is 0 or byte.MaxValue));
    }

    [Fact]
    public void CenterlineTraceReturnsPixelCenterPolylineForThickStroke()
    {
        const int width = 9;
        const int height = 13;
        byte[] mask = new byte[width * height];
        for (int y = 2; y <= 10; y++)
        {
            for (int x = 3; x <= 5; x++)
            {
                mask[y * width + x] = byte.MaxValue;
            }
        }

        DrawingPath[] paths = VectorRasterTrace.TraceCenterlines(mask, width, height);

        DrawingPath path = Assert.Single(paths);
        DrawingContour contour = Assert.Single(path.Contours);
        Assert.False(contour.IsClosed);
        Assert.True(contour.Span.Length >= 4);
        Assert.All(contour.Span.ToArray(), point =>
        {
            Assert.Equal(.5f, point.X % 1);
            Assert.Equal(.5f, point.Y % 1);
        });
    }

    [Fact]
    public void CenterlineTraceSplitsBranchesAtSharedJunctions()
    {
        const int size = 11;
        byte[] mask = new byte[size * size];
        for (int y = 2; y <= 8; y++)
        {
            for (int x = 4; x <= 6; x++)
            {
                mask[y * size + x] = byte.MaxValue;
            }
        }
        for (int y = 2; y <= 4; y++)
        {
            for (int x = 2; x <= 8; x++)
            {
                mask[y * size + x] = byte.MaxValue;
            }
        }

        DrawingPath[] paths = VectorRasterTrace.TraceCenterlines(mask, size, size);
        List<Vector2> endpoints = [];
        foreach (DrawingPath path in paths)
        {
            Vector2[] points = Assert.Single(path.Contours).Span.ToArray();
            endpoints.Add(points[0]);
            endpoints.Add(points[^1]);
        }

        Assert.True(paths.Length >= 2);
        Assert.Contains(endpoints.GroupBy(point => point), group => group.Count() > 1);
    }

    [Fact]
    public void SimplificationReducesCollinearSamplesAndCubicFitUsesBezierSegments()
    {
        DrawingPath line = DrawingPath.CreatePolyline([
            new Vector2(0, 0),
            new Vector2(1, .02f),
            new Vector2(2, -.01f),
            new Vector2(3, 0)
        ]);

        DrawingPath simplified = VectorRasterTrace.Simplify(line, .1f);
        DrawingPath fitted = VectorRasterTrace.FitCubics(
            DrawingPath.CreatePolyline([new Vector2(0, 0), new Vector2(1, 1), new Vector2(2, 0)]),
            .1f);

        Assert.Equal(2, simplified.Points.Length);
        Assert.Contains(DrawingPathVerb.CubicTo, fitted.Verbs.ToArray());
        Assert.DoesNotContain(DrawingPathVerb.LineTo, fitted.Verbs.ToArray());
    }

    [Fact]
    public void CubicFitIsInvariantUnderTranslation()
    {
        DrawingPath samples = DrawingPath.CreatePolyline([
            new Vector2(0, 0),
            new Vector2(2, .4f),
            new Vector2(4, 3),
            new Vector2(7, 4),
            new Vector2(9, 2)
        ]);
        Matrix3x2 translation = Matrix3x2.CreateTranslation(new Vector2(2, -1));

        DrawingPath expected = VectorRasterTrace.FitCubics(samples, maximumError: 100).Transform(translation);
        DrawingPath actual = VectorRasterTrace.FitCubics(samples.Transform(translation), maximumError: 100);

        Assert.Equal(expected.Verbs.Span.ToArray(), actual.Verbs.Span.ToArray());
        Vector2[] expectedPoints = expected.Points.ToArray();
        Vector2[] actualPoints = actual.Points.ToArray();
        Assert.Equal(expectedPoints.Length, actualPoints.Length);
        for (int i = 0; i < expectedPoints.Length; i++)
        {
            Assert.InRange(Vector2.Distance(expectedPoints[i], actualPoints[i]), 0, .001f);
        }
    }

    [Fact]
    public void RasterTraceValidatesMaskShapeAndTolerance()
    {
        Assert.Throws<ArgumentException>(() => VectorRasterTrace.TraceBoundaries([1, 2], 2, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => VectorRasterTrace.TraceCenterlines([1], 1, 1, float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => VectorRasterTrace.CleanupMask([1], 1, 1, maximumHolePixels: -1));
    }
}
