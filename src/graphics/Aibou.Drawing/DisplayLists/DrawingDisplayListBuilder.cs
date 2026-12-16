using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Records drawing commands into a reusable display list.</summary>
public sealed class DrawingDisplayListBuilder
{
    private readonly List<DrawingCommand> _commands = [];
    private readonly Stack<Matrix3x2> _transformStack = [];
    private Matrix3x2 _transform = Matrix3x2.Identity;
    private DrawingRect _bounds;

    /// <summary>Records a state save operation.</summary>
    public DrawingDisplayListBuilder Save()
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Save });
        _transformStack.Push(_transform);
        return this;
    }
    /// <summary>Records a state restore operation.</summary>
    public DrawingDisplayListBuilder Restore()
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Restore });
        if (_transformStack.Count > 0)
        {
            _transform = _transformStack.Pop();
        }
        return this;
    }
    /// <summary>Records a translation.</summary>
    public DrawingDisplayListBuilder Translate(float x, float y)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Translate, Value = x, ExtraValue = y });
        _transform = Matrix3x2.CreateTranslation(x, y) * _transform;
        return this;
    }
    /// <summary>Records a rotation in radians.</summary>
    public DrawingDisplayListBuilder Rotate(float radians)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Rotate, Value = radians });
        _transform = Matrix3x2.CreateRotation(radians) * _transform;
        return this;
    }
    /// <summary>Records a scale.</summary>
    public DrawingDisplayListBuilder Scale(float x, float y)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Scale, Value = x, ExtraValue = y });
        _transform = Matrix3x2.CreateScale(x, y) * _transform;
        return this;
    }
    /// <summary>Records a skew in radians.</summary>
    public DrawingDisplayListBuilder Skew(float xRadians, float yRadians)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Skew, Value = xRadians, ExtraValue = yRadians });
        _transform = Matrix3x2.CreateSkew(xRadians, yRadians) * _transform;
        return this;
    }
    /// <summary>Records a transform replacement.</summary>
    public DrawingDisplayListBuilder SetTransform(Matrix3x2 transform)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.SetTransform, Matrix = transform });
        _transform = transform;
        return this;
    }
    /// <summary>Records a transform concatenation.</summary>
    public DrawingDisplayListBuilder Transform(Matrix3x2 transform)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Transform, Matrix = transform });
        _transform = transform * _transform;
        return this;
    }
    /// <summary>Records a rectangular clip.</summary>
    public DrawingDisplayListBuilder ClipRect(DrawingRect rect)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.ClipRect, Rect = rect });
        return this;
    }
    /// <summary>Records a path clip.</summary>
    public DrawingDisplayListBuilder ClipPath(DrawingPath path)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.ClipPath, Path = path });
        return this;
    }
    /// <summary>Records a layer push.</summary>
    public DrawingDisplayListBuilder PushLayer(DrawingLayerDesc description)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.PushLayer, Layer = description });
        return this;
    }
    /// <summary>Records a layer pop.</summary>
    public DrawingDisplayListBuilder PopLayer()
    {
        _commands.Add(new() { Kind = DrawingCommandKind.PopLayer });
        return this;
    }
    /// <summary>Records a clear operation.</summary>
    public DrawingDisplayListBuilder Clear(DrawingColor color)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.Clear, Color = color });
        return this;
    }
    /// <summary>Records a rectangle fill.</summary>
    public DrawingDisplayListBuilder FillRect(DrawingRect rect, DrawingBrush brush)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.FillRect, Rect = rect, Brush = brush });
        Include(rect);
        return this;
    }
    /// <summary>Records a rectangle stroke.</summary>
    public DrawingDisplayListBuilder StrokeRect(DrawingRect rect, DrawingBrush brush, DrawingStrokeStyle style)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.StrokeRect, Rect = rect, Brush = brush, Stroke = style });
        Include(Expand(rect, style));
        return this;
    }
    /// <summary>Records a rounded rectangle fill.</summary>
    public DrawingDisplayListBuilder FillRoundedRect(DrawingRoundedRect rect, DrawingBrush brush)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.FillRoundedRect, RoundedRect = rect, Brush = brush });
        Include(rect.Rect);
        return this;
    }
    /// <summary>Records a rounded rectangle stroke.</summary>
    public DrawingDisplayListBuilder StrokeRoundedRect(DrawingRoundedRect rect, DrawingBrush brush, DrawingStrokeStyle style)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.StrokeRoundedRect, RoundedRect = rect, Brush = brush, Stroke = style });
        Include(Expand(rect.Rect, style));
        return this;
    }
    /// <summary>Records an ellipse fill.</summary>
    public DrawingDisplayListBuilder FillEllipse(DrawingEllipse ellipse, DrawingBrush brush)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.FillEllipse, Ellipse = ellipse, Brush = brush });
        Include(EllipseBounds(ellipse));
        return this;
    }
    /// <summary>Records an ellipse stroke.</summary>
    public DrawingDisplayListBuilder StrokeEllipse(DrawingEllipse ellipse, DrawingBrush brush, DrawingStrokeStyle style)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.StrokeEllipse, Ellipse = ellipse, Brush = brush, Stroke = style });
        Include(Expand(EllipseBounds(ellipse), style));
        return this;
    }
    /// <summary>Records a stroked line.</summary>
    public DrawingDisplayListBuilder DrawLine(Vector2 start, Vector2 end, DrawingBrush brush, DrawingStrokeStyle style)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.DrawLine, First = start, Second = end, Brush = brush, Stroke = style });
        Include(Expand(new DrawingRect(MathF.Min(start.X, end.X), MathF.Min(start.Y, end.Y), MathF.Abs(end.X - start.X), MathF.Abs(end.Y - start.Y)), style));
        return this;
    }
    /// <summary>Records a path fill.</summary>
    public DrawingDisplayListBuilder FillPath(DrawingPath path, DrawingBrush brush)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.FillPath, Path = path, Brush = brush });
        Include(path.Bounds);
        return this;
    }
    /// <summary>Records a path stroke.</summary>
    public DrawingDisplayListBuilder StrokePath(DrawingPath path, DrawingBrush brush, DrawingStrokeStyle style)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.StrokePath, Path = path, Brush = brush, Stroke = style });
        Include(Expand(path.Bounds, style));
        return this;
    }
    /// <summary>Records an image draw.</summary>
    public DrawingDisplayListBuilder DrawImage(IDrawingImage image, DrawingRect source, DrawingRect destination, float opacity = 1)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.DrawImage, Image = image, Source = source, Rect = destination, Value = opacity });
        Include(destination);
        return this;
    }
    /// <summary>Records a glyph run draw.</summary>
    public DrawingDisplayListBuilder DrawGlyphRun(DrawingGlyphRun glyphRun, Vector2 origin, DrawingBrush brush)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.DrawGlyphRun, GlyphRun = glyphRun, First = origin, Brush = brush });
        DrawingRect bounds = default;
        foreach (DrawingPositionedGlyph glyph in glyphRun.Glyphs.Span)
        {
            DrawingRect glyphBounds = glyph.Metrics.Bounds;
            bounds = bounds.Union(new DrawingRect(origin.X + glyph.Position.X + glyphBounds.X, origin.Y + glyph.Position.Y + glyphBounds.Y, glyphBounds.Width, glyphBounds.Height));
        }
        Include(bounds);
        return this;
    }
    /// <summary>Records a nested display list.</summary>
    public DrawingDisplayListBuilder DrawDisplayList(DrawingDisplayList displayList)
    {
        _commands.Add(new() { Kind = DrawingCommandKind.DrawDisplayList, DisplayList = displayList });
        Include(displayList.Bounds);
        return this;
    }
    /// <summary>Creates an immutable display list.</summary>
    public DrawingDisplayList Build() => new(_commands.ToArray(), _bounds);
    /// <summary>Clears recorded commands and bounds.</summary>
    public void Reset()
    {
        _commands.Clear();
        _transformStack.Clear();
        _transform = Matrix3x2.Identity;
        _bounds = default;
    }

    private void Include(DrawingRect rect) => _bounds = _bounds.Union(TransformBounds(rect, _transform));

    private static DrawingRect Expand(DrawingRect rect, DrawingStrokeStyle style)
    {
        float half = MathF.Max(0, style.Width / 2);
        float expansion = half * MathF.Max(1, style.MiterLimit);
        if (style.LineCap == DrawingLineCap.Square)
        {
            expansion = MathF.Max(expansion, half * MathF.Sqrt(2));
        }

        return rect.Inflate(expansion);
    }

    private static DrawingRect TransformBounds(DrawingRect rect, Matrix3x2 transform)
    {
        Vector2 a = Vector2.Transform(rect.Min, transform), b = Vector2.Transform(new(rect.X + rect.Width, rect.Y), transform);
        Vector2 c = Vector2.Transform(rect.Max, transform), d = Vector2.Transform(new(rect.X, rect.Y + rect.Height), transform);
        float left = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X)), top = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float right = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X)), bottom = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        return new(left, top, right - left, bottom - top);
    }

    private static DrawingRect EllipseBounds(DrawingEllipse ellipse) => new(ellipse.Center.X - ellipse.RadiusX, ellipse.Center.Y - ellipse.RadiusY, ellipse.RadiusX * 2, ellipse.RadiusY * 2);
}
