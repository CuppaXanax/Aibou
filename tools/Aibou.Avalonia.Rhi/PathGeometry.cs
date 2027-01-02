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
    public static DrawingPath Path(this IGeometryImpl impl) => ((PathGeometry)impl).Fill;
    public static DrawingPath Outline(this IGeometryImpl impl) => ((PathGeometry)impl).Data;
    public static DrawingStrokeStyle Stroke(this IPen pen) => new((float)pen.Thickness,
        pen.LineCap switch { PenLineCap.Round => DrawingLineCap.Round, PenLineCap.Square => DrawingLineCap.Square, _ => DrawingLineCap.Butt },
        pen.LineJoin switch { PenLineJoin.Round => DrawingLineJoin.Round, PenLineJoin.Bevel => DrawingLineJoin.Bevel, _ => DrawingLineJoin.Miter },
        (float)pen.MiterLimit, pen.DashStyle?.Dashes?.Select(d => (float)(d * pen.Thickness)).ToArray(),
        (float)((pen.DashStyle?.Offset ?? 0) * pen.Thickness));
    public static DrawingPath Rounded(this RoundedRect rounded)
    {
        var rect = rounded.Rect;
        var tl = rounded.RadiiTopLeft;
        var tr = rounded.RadiiTopRight;
        var br = rounded.RadiiBottomRight;
        var bl = rounded.RadiiBottomLeft;
        double factor = Math.Min(1, Math.Min(
            rect.Width / Math.Max(double.Epsilon, Math.Max(tl.X + tr.X, bl.X + br.X)),
            rect.Height / Math.Max(double.Epsilon, Math.Max(tl.Y + bl.Y, tr.Y + br.Y))));
        tl *= factor;
        tr *= factor;
        bl *= factor;
        br *= factor;
        return new DrawingPathBuilder()
            .MoveTo(new((float)(rect.Left + tl.X), (float)rect.Top))
            .LineTo(new((float)(rect.Right - tr.X), (float)rect.Top))
            .ArcTo(new((float)rect.Right, (float)(rect.Top + tr.Y)), (float)tr.X, (float)tr.Y)
            .LineTo(new((float)rect.Right, (float)(rect.Bottom - br.Y)))
            .ArcTo(new((float)(rect.Right - br.X), (float)rect.Bottom), (float)br.X, (float)br.Y)
            .LineTo(new((float)(rect.Left + bl.X), (float)rect.Bottom))
            .ArcTo(new((float)rect.Left, (float)(rect.Bottom - bl.Y)), (float)bl.X, (float)bl.Y)
            .LineTo(new((float)rect.Left, (float)(rect.Top + tl.Y)))
            .ArcTo(new((float)(rect.Left + tl.X), (float)rect.Top), (float)tl.X, (float)tl.Y).Close().Build();
    }
}

internal class PathGeometry(DrawingPath data, DrawingPath? fill = null) : IGeometryImpl
{
    private DrawingPathMeasurer? _measure;
    private DrawingPathMeasurer Measure => _measure ??= new(Data);
    public DrawingPath Data { get; } = data;
    public DrawingPath Fill { get; } = fill ?? data;
    public IGeometryImpl GeometryImpl => this;
    public Rect Bounds => new(Data.Bounds.X, Data.Bounds.Y, Data.Bounds.Width, Data.Bounds.Height);
    public double ContourLength => Measure.TotalLength;
    public Rect GetRenderBounds(IPen? pen) => Bounds.Inflate((pen?.Thickness ?? 0) * 0.5);
    public bool FillContains(Point point) => DrawingPathHitTester.HitTestFill(Fill, point.Value());
    public bool StrokeContains(IPen? pen, Point point) =>
        pen is not null && DrawingPathHitTester.HitTestStroke(Data, point.Value(), pen.Stroke());
    public IGeometryImpl GetWidenedGeometry(IPen pen)
    {
        var mesh = DrawingPathTessellator.TessellateStroke(Data, pen.Stroke());
        var builder = new DrawingPathBuilder { FillRule = DrawingFillRule.NonZero };
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]];
            var b = mesh.Vertices[mesh.Indices[i + 1]];
            var c = mesh.Vertices[mesh.Indices[i + 2]];
            if ((b.X - a.X) * (c.Y - a.Y) < (b.Y - a.Y) * (c.X - a.X))
            {
                (b, c) = (c, b);
            }
            builder.MoveTo(a).LineTo(b).LineTo(c).Close();
        }
        return new PathGeometry(builder.Build());
    }
    public IntersectionResult GetFillIntersectionResult(IGeometryImpl other)
    {
        if (Intersect(other).Path().Verbs.IsEmpty)
        {
            return IntersectionResult.Empty;
        }
        if (DrawingPathBoolean.Combine(Fill, other.Path(), DrawingBooleanOp.Difference).Verbs.IsEmpty)
        {
            return IntersectionResult.FullyInside;
        }
        return DrawingPathBoolean.Combine(other.Path(), Fill, DrawingBooleanOp.Difference).Verbs.IsEmpty
            ? IntersectionResult.FullyContains : IntersectionResult.Intersects;
    }
    public IGeometryImpl Intersect(IGeometryImpl other) =>
        new PathGeometry(DrawingPathBoolean.Combine(Fill, other.Path(), DrawingBooleanOp.Intersection));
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
        : PathGeometry(source.Data.Transform(matrix.Value()), source.Fill.Transform(matrix.Value())), ITransformedGeometryImpl
    {
        public IGeometryImpl SourceGeometry => source;
        public Matrix Transform => matrix;
    }
}

internal sealed class PathBuilder : IStreamGeometryBuilder
{
    private readonly DrawingPathBuilder _stroke = new();
    private readonly DrawingPathBuilder _fill = new();
    private readonly DrawingPathBuilder _path = new();
    private bool _filled;
    public PathBuilder(IGeometryImpl? existing)
    {
        if (existing is not null)
        {
            _stroke.AddPath(existing.Outline());
            _fill.AddPath(existing.Path());
            _fill.FillRule = existing.Path().FillRule;
        }
    }
    public void SetFillRule(FillRule rule) =>
        _fill.FillRule = rule == FillRule.EvenOdd ? DrawingFillRule.EvenOdd : DrawingFillRule.NonZero;
    public void BeginFigure(Point start, bool filled)
    {
        _filled = filled;
        _path.Reset();
        _path.MoveTo(start.Value());
    }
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
        var figure = _path.Build();
        _stroke.AddPath(figure);
        if (_filled)
        {
            _fill.AddPath(figure);
        }
    }
    public IGeometryImpl ToGeometry() => new PathGeometry(_stroke.Build(), _fill.Build());
    public void Dispose() { }
}
