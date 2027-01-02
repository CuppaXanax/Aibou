using System.Numerics;
using Aibou.Drawing;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace Aibou.Avalonia.Rhi;

internal static class ConvertDrawing
{
    public static Vector2 Value(this Point p) => new((float)p.X, (float)p.Y);
    public static DrawingRect Value(this Rect r) => new((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);
    public static DrawingEllipse Ellipse(this Rect r) => new(r.Center.Value(), (float)r.Width / 2, (float)r.Height / 2);
    public static Matrix3x2 Value(this Matrix m) => new((float)m.M11, (float)m.M12, (float)m.M21, (float)m.M22,
        (float)m.M31, (float)m.M32);
    public static DrawingPath Path(this IGeometryImpl impl) => ((PathGeometry)impl).Data;
    public static DrawingStrokeStyle Stroke(this IPen pen) => new((float)pen.Thickness);
}

internal class PathGeometry(DrawingPath data) : IGeometryImpl
{
    private DrawingPathMeasurer? _measure;
    private DrawingPathMeasurer Measure => _measure ??= new(Data);
    public DrawingPath Data { get; } = data;
    public IGeometryImpl GeometryImpl => this;
    public Rect Bounds => new(Data.Bounds.X, Data.Bounds.Y, Data.Bounds.Width, Data.Bounds.Height);
    public double ContourLength => Measure.TotalLength;
    public Rect GetRenderBounds(IPen? pen) => Bounds.Inflate((pen?.Thickness ?? 0) * 0.5);
    public bool FillContains(Point point) => DrawingPathHitTester.HitTestFill(Data, point.Value());
    public bool StrokeContains(IPen? pen, Point point) =>
        pen is not null && DrawingPathHitTester.HitTestStroke(Data, point.Value(), pen.Stroke());
    public IGeometryImpl GetWidenedGeometry(IPen pen) => throw new NotSupportedException();
    public IntersectionResult GetFillIntersectionResult(IGeometryImpl other) => throw new NotSupportedException();
    public IGeometryImpl Intersect(IGeometryImpl other) =>
        new PathGeometry(DrawingPathBoolean.Combine(Data, other.Path(), DrawingBooleanOp.Intersection));
    public ITransformedGeometryImpl WithTransform(Matrix transform) => new Transformed(this, transform);
    public bool TryGetPointAtDistance(double distance, out Point point) =>
        TryGetPointAndTangentAtDistance(distance, out point, out _);

    public bool TryGetPointAndTangentAtDistance(double distance, out Point point, out Point tangent)
    {
        bool found = Measure.SampleAtDistance((float)distance, out var p, out var t);
        point = new(p.X, p.Y);
        tangent = new(t.X, t.Y);
        return found;
    }

    public bool TryGetSegment(double start, double end, bool startOnBeginFigure, out IGeometryImpl segment)
    {
        segment = new PathGeometry(Measure.Trim((float)start, (float)end));
        return end > start;
    }

    private sealed class Transformed(PathGeometry source, Matrix matrix)
        : PathGeometry(source.Data.Transform(matrix.Value())), ITransformedGeometryImpl
    {
        public IGeometryImpl SourceGeometry => source;
        public Matrix Transform => matrix;
    }
}

internal sealed class PathBuilder : IStreamGeometryBuilder
{
    private readonly DrawingPathBuilder _path = new();
    public void SetFillRule(FillRule rule) =>
        _path.FillRule = rule == FillRule.EvenOdd ? DrawingFillRule.EvenOdd : DrawingFillRule.NonZero;
    public void BeginFigure(Point start, bool filled) => _path.MoveTo(start.Value());
    public void LineTo(Point p, bool stroked) => _path.LineTo(p.Value());
    public void CubicBezierTo(Point a, Point b, Point c, bool stroked) => _path.CubicTo(a.Value(), b.Value(), c.Value());
    public void QuadraticBezierTo(Point a, Point b, bool stroked) => _path.QuadTo(a.Value(), b.Value());
    public void ArcTo(Point end, Size size, double rotation, bool large, SweepDirection sweep, bool stroked) =>
        _path.ArcTo(end.Value(), (float)size.Width, (float)size.Height, float.DegreesToRadians((float)rotation),
            large, sweep == SweepDirection.Clockwise);
    public void EndFigure(bool closed)
    {
        if (closed)
        {
            _path.Close();
        }
    }
    public IGeometryImpl ToGeometry() => new PathGeometry(_path.Build());
    public void Dispose() { }
}
