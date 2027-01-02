using Aibou.Drawing;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using DrawingBrush = Aibou.Drawing.DrawingBrush;

namespace Aibou.Avalonia.Rhi;

// Retain two ordered islands of UI around a single live custom draw operation.
internal sealed class CanvasContext(RhiPresenter presenter, PixelSize size, double scale) : IDrawingContextImpl
{
    private readonly Stack<Rect> _clips = new();
    private readonly Stack<double> _opacity = new();
    private DrawingDisplayListBuilder _commands = new();
    private DrawingDisplayList? _below;
    private Rect _destination;
    private Rect _visible;
    private Matrix _transform = Matrix.Identity;
    private bool _disposed;
    private double Opacity => _opacity.TryPeek(out double top) ? top : 1;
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
    private DrawingBrush Brush(IBrush brush) => brush is ISolidColorBrush solid
        ? DrawingBrush.Solid(Convert(solid.Color), (float)(solid.Opacity * Opacity))
        : throw new NotSupportedException($"Brush type {brush.GetType().Name} is not supported.");

    public void Clear(Color color) => _commands.Clear(Convert(color));
    public void DrawLine(IPen? pen, Point start, Point end)
    {
        if (pen?.Brush is { } brush)
        {
            _commands.DrawLine(start.Value(), end.Value(), Brush(brush), pen.Stroke());
        }
    }
    public void DrawGlyphRun(IBrush? foreground, IGlyphRunImpl glyphRun)
    {
        if (foreground is null)
        {
            return;
        }
        var run = (PositionedRun)glyphRun;
        _commands.DrawGlyphRun(run.Run, run.BaselineOrigin.Value(), Brush(foreground));
    }
    public void DrawGeometry(IBrush? brush, IPen? pen, IGeometryImpl geometry)
    {
        if (brush is not null)
        {
            _commands.FillPath(geometry.Path(), Brush(brush));
        }
        if (pen?.Brush is { } stroke)
        {
            _commands.StrokePath(geometry.Path(), Brush(stroke), pen.Stroke());
        }
    }
    public void DrawRectangle(IBrush? brush, IPen? pen, RoundedRect rect, BoxShadows shadows)
    {
        var box = rect.Rect.Value();
        if (rect.IsRounded)
        {
            var rounded = new DrawingRoundedRect(box, (float)rect.RadiiTopLeft.X, (float)rect.RadiiTopLeft.Y);
            DrawGeometry(brush, pen, new PathGeometry(DrawingPath.CreateRoundedRect(rounded)));
            return;
        }
        if (brush is not null)
        {
            _commands.FillRect(box, Brush(brush));
        }
        if (pen?.Brush is { } stroke)
        {
            _commands.StrokeRect(box, Brush(stroke), pen.Stroke());
        }
    }
    public void DrawEllipse(IBrush? brush, IPen? pen, Rect rect) =>
        DrawGeometry(brush, pen, new PathGeometry(DrawingPath.CreateEllipse(rect.Ellipse())));

    public void PushClip(Rect clip)
    {
        _clips.Push(Clip.Intersect(clip.TransformToAABB(Transform)));
        _commands.Save().ClipRect(clip.Value());
    }
    public void PushClip(RoundedRect clip)
    {
        if (clip.IsRounded)
        {
            throw new NotSupportedException("Rounded clips are not supported.");
        }
        PushClip(clip.Rect);
    }
    public void PopClip()
    {
        _clips.Pop();
        _commands.Restore().SetTransform(Transform.Value());
    }
    public void PushOpacity(double opacity, Rect? bounds) => _opacity.Push(Opacity * opacity);
    public void PopOpacity() => _opacity.Pop();
    public void PushLayer(Rect bounds) => _commands.PushLayer(new DrawingLayerDesc(opacity: 1));
    public void PopLayer() => _commands.PopLayer();
    public void PushRenderOptions(RenderOptions options) { }
    public void PopRenderOptions() { }
    public void PushTextOptions(TextOptions options) { }
    public void PopTextOptions() { }
    public void PushGeometryClip(IGeometryImpl geometry) => throw new NotSupportedException();
    public void PopGeometryClip() => throw new NotSupportedException();
    public void PushClip(IPlatformRenderInterfaceRegion region) => throw new NotSupportedException();
    public void PushOpacityMask(IBrush mask, Rect bounds) => throw new NotSupportedException();
    public void PopOpacityMask() => throw new NotSupportedException();
    public void DrawRegion(IBrush? brush, IPen? pen, IPlatformRenderInterfaceRegion region) => throw new NotSupportedException();
    public void DrawBitmap(IBitmapImpl bitmap, double opacity, Rect source, Rect destination) => throw new NotSupportedException();
    public void DrawBitmap(IBitmapImpl bitmap, IBrush mask, Rect source, Rect destination) => throw new NotSupportedException();
    public IDrawingContextLayerImpl CreateLayer(PixelSize layerSize) => throw new NotSupportedException();

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            try
            {
                presenter.Update(size, scale, _below, _destination, _visible, _commands.Build());
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                throw;
            }
        }
    }
}
