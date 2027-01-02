using Aibou.Drawing;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using DrawingBrush = Aibou.Drawing.DrawingBrush;
using Matrix3x2 = System.Numerics.Matrix3x2;

namespace Aibou.Avalonia.Rhi;

// Retain two ordered islands of UI around a single live custom draw operation.
internal sealed class CanvasContext(RhiPresenter presenter, PixelSize size, double scale,
    Action<DrawingDisplayList>? offscreen = null) : IDrawingContextImpl
{
    private readonly Stack<Rect> _clips = new();
    private readonly Stack<bool> _opacity = new();
    private readonly Stack<bool> _maskedClips = new();
    private readonly Stack<(DrawingPath Path, DrawingBrush Brush, Matrix Transform)> _masks = new();
    private DrawingDisplayListBuilder _commands = new();
    private DrawingDisplayList? _below;
    private Rect _destination;
    private Rect _visible;
    private Matrix _transform = Matrix.Identity;
    private bool _disposed;
    private Rect Clip => _clips.TryPeek(out var rect) ? rect : new Rect(0, 0, size.Width, size.Height);

    public Matrix Transform
    {
        get => _transform;
        set
        {
            _transform = value;
            _commands.SetTransform(value.Value());
        }
    }

    public object? GetFeature(Type type) => type == typeof(CanvasContext) ? this : null;
    public void DrawViewport(Rect rect)
    {
        if (_below is not null)
        {
            throw new NotSupportedException("Only one live RHI viewport per window is supported.");
        }
        _destination = rect.TransformToAABB(Transform);
        _visible = _destination.Intersect(Clip);
        _below = _commands.Build();
        _commands = new DrawingDisplayListBuilder().Clear(DrawingColor.Transparent);
        foreach (var clip in _clips.Reverse())
        {
            _commands.Save().ClipRect(clip.Value());
        }
        _commands.SetTransform(Transform.Value());
    }

    private static DrawingColor Convert(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
    private static DrawingBrush Brush(IBrush brush, Rect bounds)
    {
        float opacity = (float)brush.Opacity;
        if (brush is ISolidColorBrush solid)
        {
            return DrawingBrush.Solid(Convert(solid.Color), opacity);
        }
        var origin = brush.TransformOrigin.ToPixels(bounds).Value();
        var transform = brush.Transform is { } t ?
            Matrix3x2.CreateTranslation(-origin) * t.Value.Value() * Matrix3x2.CreateTranslation(origin) : Matrix3x2.Identity;
        if (brush is IGradientBrush gradient)
        {
            var stops = gradient.GradientStops.Select(static stop => new DrawingGradientStop((float)stop.Offset, Convert(stop.Color)))
                .OrderBy(static stop => stop.Offset).ToArray();
            var mode = gradient.SpreadMethod switch
            {
                GradientSpreadMethod.Reflect => DrawingExtendMode.Mirror,
                GradientSpreadMethod.Repeat => DrawingExtendMode.Repeat,
                _ => DrawingExtendMode.Clamp
            };
            if (gradient is ILinearGradientBrush line)
            {
                return DrawingBrush.LinearGradient(line.StartPoint.ToPixels(bounds).Value(), line.EndPoint.ToPixels(bounds).Value(),
                    stops, mode, transform, opacity);
            }
            if (gradient is IRadialGradientBrush radial)
            {
                var center = radial.Center.ToPixels(bounds).Value();
                if (radial.GradientOrigin.ToPixels(bounds) != radial.Center.ToPixels(bounds))
                {
                    return UnsupportedBrush("Off-centre radial gradient");
                }
                float rx = (float)radial.RadiusX.ToValue(bounds.Width);
                float ry = (float)radial.RadiusY.ToValue(bounds.Height);
                return DrawingBrush.RadialGradient(center, rx, stops, mode,
                    Matrix3x2.CreateScale(1, ry / Math.Max(rx, float.Epsilon), center) * transform, opacity);
            }
        }
        if (brush is IImageBrush image && image.Source?.GetBitmap() is RhiBitmap bitmap)
        {
            var size = bitmap.PixelSize.ToSizeWithDpi(bitmap.Dpi);
            var source = image.SourceRect.ToPixels(size);
            var tile = image.DestinationRect.ToPixels(bounds);
            if (source.Width <= 0 || source.Height <= 0 || tile.Width <= 0 || tile.Height <= 0 ||
                bounds.Width <= 0 || bounds.Height <= 0)
            {
                return DrawingBrush.Solid(DrawingColor.Transparent);
            }
            var stretch = image.Stretch.CalculateScaling(tile.Size, source.Size);
            double x = tile.X + (tile.Width - source.Width * stretch.X) *
                (image.AlignmentX == AlignmentX.Left ? 0 : image.AlignmentX == AlignmentX.Right ? 1 : 0.5);
            double y = tile.Y + (tile.Height - source.Height * stretch.Y) *
                (image.AlignmentY == AlignmentY.Top ? 0 : image.AlignmentY == AlignmentY.Bottom ? 1 : 0.5);
            var mapping = Matrix3x2.CreateScale((float)size.Width, (float)size.Height)
                * Matrix3x2.CreateTranslation((float)-source.X, (float)-source.Y)
                * Matrix3x2.CreateScale((float)stretch.X, (float)stretch.Y)
                * Matrix3x2.CreateTranslation((float)x, (float)y) * transform
                * Matrix3x2.CreateTranslation((float)-bounds.X, (float)-bounds.Y)
                * Matrix3x2.CreateScale(1f / (float)bounds.Width, 1f / (float)bounds.Height);
            return DrawingBrush.Image(bitmap.Image, mapping, image.TileMode switch
            {
                TileMode.None => DrawingExtendMode.Clamp,
                TileMode.Tile => DrawingExtendMode.Repeat,
                _ => DrawingExtendMode.Mirror
            }, opacity);
        }
        return UnsupportedBrush(brush.GetType().Name);
    }

    private static DrawingBrush UnsupportedBrush(string name)
    {
        Console.Error.WriteLine($"Unsupported Avalonia brush: {name}; drawing magenta.");
        return DrawingBrush.Solid(new DrawingColor(1, 0, 1));
    }

    public void Clear(Color color) => _commands.Clear(Convert(color));
    public void DrawLine(IPen? pen, Point start, Point end)
    {
        if (pen?.Brush is { } brush)
        {
            _commands.DrawLine(start.Value(), end.Value(), Brush(brush, new Rect(start, end).Normalize()), pen.Stroke());
        }
    }
    public void DrawGlyphRun(IBrush? foreground, IGlyphRunImpl glyphRun)
    {
        if (foreground is null)
        {
            return;
        }
        var run = (PositionedRun)glyphRun;
        _commands.DrawGlyphRun(run.Run, run.BaselineOrigin.Value(), Brush(foreground, run.Bounds));
    }
    public void DrawGeometry(IBrush? brush, IPen? pen, IGeometryImpl geometry)
    {
        if (brush is not null)
        {
            _commands.FillPath(geometry.Path(), Brush(brush, geometry.Bounds));
        }
        if (pen?.Brush is { } stroke)
        {
            _commands.StrokePath(geometry.Outline(), Brush(stroke, geometry.Bounds), pen.Stroke());
        }
    }
    public void DrawRectangle(IBrush? brush, IPen? pen, RoundedRect rect, BoxShadows shadows)
    {
        foreach (var shadow in shadows)
        {
            if (!shadow.IsInset)
            {
                DrawShadow(rect, shadow);
            }
        }
        var box = rect.Rect.Value();
        if (rect.IsRounded)
        {
            DrawGeometry(brush, pen, new PathGeometry(rect.Rounded()));
        }
        else
        {
            if (brush is not null)
            {
                _commands.FillRect(box, Brush(brush, rect.Rect));
            }
            if (pen?.Brush is { } stroke)
            {
                _commands.StrokeRect(box, Brush(stroke, rect.Rect), pen.Stroke());
            }
        }
        foreach (var shadow in shadows)
        {
            if (shadow.IsInset)
            {
                DrawShadow(rect, shadow);
            }
        }
    }
    private void DrawShadow(RoundedRect rect, BoxShadow shadow)
    {
        if (shadow.Color.A == 0)
        {
            return;
        }
        double spread = shadow.IsInset ? -shadow.Spread : shadow.Spread;
        var shape = rect.Inflate(spread, spread).Rounded().Transform(
            Matrix3x2.CreateTranslation((float)shadow.OffsetX, (float)shadow.OffsetY));
        var paint = DrawingBrush.Solid(Convert(shadow.Color));
        var blur = DrawingImageEffect.GaussianBlur((float)(shadow.Blur * scale * 0.5));
        _commands.PushLayer(new DrawingLayerDesc(1)).PushLayer(new DrawingLayerDesc(1, effect: blur));
        if (shadow.IsInset)
        {
            var inverse = new DrawingPathBuilder { FillRule = DrawingFillRule.EvenOdd };
            var margin = Math.Abs(spread) + Math.Abs(shadow.OffsetX) + Math.Abs(shadow.OffsetY) + shadow.Blur * 3 + 1;
            shape = inverse.AddRect(rect.Rect.Inflate(margin).Value()).AddPath(shape).Build();
        }
        _commands.FillPath(shape, paint).PopLayer()
            .PushLayer(new DrawingLayerDesc(1, shadow.IsInset ? DrawingBlendMode.DestinationIn : DrawingBlendMode.DestinationOut))
            .FillPath(rect.Rounded(), DrawingBrush.Solid(DrawingColor.White)).PopLayer().PopLayer();
    }
    public void DrawEllipse(IBrush? brush, IPen? pen, Rect rect) =>
        DrawGeometry(brush, pen, new PathGeometry(DrawingPath.CreateEllipse(rect.Ellipse())));

    public void PushClip(Rect clip)
    {
        _clips.Push(Clip.Intersect(clip.TransformToAABB(Transform)));
        _maskedClips.Push(false);
        _commands.Save().ClipRect(clip.Value());
    }
    public void PushClip(RoundedRect clip)
    {
        if (clip.IsRounded)
        {
            PushGeometryClip(new PathGeometry(clip.Rounded()));
            return;
        }
        PushClip(clip.Rect);
    }
    public void PopClip()
    {
        _clips.Pop();
        if (_maskedClips.Pop())
        {
            PopOpacityMask();
        }
        _commands.Restore().SetTransform(Transform.Value());
    }
    public void PushOpacity(double opacity, Rect? bounds)
    {
        _opacity.Push(opacity < 1);
        if (opacity < 1)
        {
            _commands.PushLayer(new DrawingLayerDesc((float)opacity));
        }
    }
    public void PopOpacity()
    {
        if (_opacity.Pop())
        {
            _commands.PopLayer().SetTransform(Transform.Value());
        }
    }
    public void PushLayer(Rect bounds) => _commands.PushLayer(new DrawingLayerDesc(opacity: 1));
    public void PopLayer() => _commands.PopLayer();
    public void PushRenderOptions(RenderOptions options) { }
    public void PopRenderOptions() { }
    public void PushTextOptions(TextOptions options) { }
    public void PopTextOptions() { }
    public void PushGeometryClip(IGeometryImpl geometry)
    {
        _clips.Push(Clip.Intersect(geometry.Bounds.TransformToAABB(Transform)));
        _maskedClips.Push(true);
        _commands.Save().ClipRect(geometry.Bounds.Value()).PushLayer(new DrawingLayerDesc(1));
        _masks.Push((geometry.Path(), DrawingBrush.Solid(DrawingColor.White), Transform));
    }
    public void PopGeometryClip() => PopClip();
    public void PushClip(IPlatformRenderInterfaceRegion region) => PushGeometryClip(Region.Geometry(region));
    public void PushOpacityMask(IBrush mask, Rect bounds)
    {
        _masks.Push((DrawingPath.CreateRect(bounds.Value()), Brush(mask, bounds), Transform));
        _commands.PushLayer(new DrawingLayerDesc(1));
    }
    public void PopOpacityMask()
    {
        var mask = _masks.Pop();
        _commands.PushLayer(new DrawingLayerDesc(1, DrawingBlendMode.DestinationIn))
            .SetTransform(mask.Transform.Value()).FillPath(mask.Path, mask.Brush)
            .PopLayer().PopLayer().SetTransform(Transform.Value());
    }
    public void DrawRegion(IBrush? brush, IPen? pen, IPlatformRenderInterfaceRegion region) =>
        DrawGeometry(brush, pen, Region.Geometry(region));
    public void DrawBitmap(IBitmapImpl bitmap, double opacity, Rect source, Rect destination) =>
        _commands.DrawImage(((RhiBitmap)bitmap).Image, source.Value(), destination.Value(), (float)opacity);
    public void DrawBitmap(IBitmapImpl bitmap, IBrush mask, Rect source, Rect destination)
    {
        PushOpacityMask(mask, destination);
        DrawBitmap(bitmap, 1, source, destination);
        PopOpacityMask();
    }
    public IDrawingContextLayerImpl CreateLayer(PixelSize layerSize) =>
        new RhiBitmap(presenter, layerSize, new Vector(scale * 96, scale * 96), PixelFormat.Rgba8888, AlphaFormat.Premul);

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            try
            {
                if (offscreen is not null)
                {
                    offscreen(_commands.Build());
                }
                else
                {
                    presenter.Update(size, scale, _below, _destination, _visible, _commands.Build());
                }
            }
            catch (Exception error)
            {
                if (presenter.HandleLoss(error))
                {
                    return;
                }
                Console.Error.WriteLine(error);
                throw;
            }
        }
    }
}
