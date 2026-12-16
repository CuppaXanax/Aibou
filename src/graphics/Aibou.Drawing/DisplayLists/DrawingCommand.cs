using System.Numerics;

namespace Aibou.Drawing;

internal readonly struct DrawingCommand
{
    public DrawingCommandKind Kind { get; init; }
    public DrawingRect Rect { get; init; }
    public DrawingRoundedRect RoundedRect { get; init; }
    public DrawingEllipse Ellipse { get; init; }
    public DrawingColor Color { get; init; }
    public DrawingBrush? Brush { get; init; }
    public DrawingStrokeStyle? Stroke { get; init; }
    public DrawingPath? Path { get; init; }
    public IDrawingImage? Image { get; init; }
    public DrawingRect Source { get; init; }
    public DrawingGlyphRun? GlyphRun { get; init; }
    public DrawingDisplayList? DisplayList { get; init; }
    public DrawingLayerDesc Layer { get; init; }
    public Vector2 First { get; init; }
    public Vector2 Second { get; init; }
    public Matrix3x2 Matrix { get; init; }
    public float Value { get; init; }
    public float ExtraValue { get; init; }

    internal bool UsesStrokeGeometry => Kind is DrawingCommandKind.StrokeRect or DrawingCommandKind.StrokeRoundedRect or
        DrawingCommandKind.StrokeEllipse or DrawingCommandKind.DrawLine or DrawingCommandKind.StrokePath;

    internal DrawingPath? CreateTessellatedPath() => Kind switch
    {
        DrawingCommandKind.FillRoundedRect or DrawingCommandKind.StrokeRoundedRect => DrawingPath.CreateRoundedRect(RoundedRect),
        DrawingCommandKind.FillEllipse or DrawingCommandKind.StrokeEllipse => DrawingPath.CreateEllipse(Ellipse),
        DrawingCommandKind.DrawLine => DrawingPath.CreatePolyline([First, Second]),
        DrawingCommandKind.StrokeRect => DrawingPath.CreateRect(Rect),
        DrawingCommandKind.FillPath or DrawingCommandKind.StrokePath => Path,
        _ => null
    };

    public void Replay(IDrawingCanvas canvas, Matrix3x2 baseTransform, DrawingPath? cachedPath = null, DrawingMesh2D? cachedMesh = null)
    {
        switch (Kind)
        {
            case DrawingCommandKind.Save:
                canvas.Save();
                break;
            case DrawingCommandKind.Restore:
                canvas.Restore();
                break;
            case DrawingCommandKind.Translate:
                canvas.Translate(Value, ExtraValue);
                break;
            case DrawingCommandKind.Rotate:
                canvas.Rotate(Value);
                break;
            case DrawingCommandKind.Scale:
                canvas.Scale(Value, ExtraValue);
                break;
            case DrawingCommandKind.Skew:
                canvas.Skew(Value, ExtraValue);
                break;
            case DrawingCommandKind.SetTransform:
                canvas.SetTransform(Matrix * baseTransform);
                break;
            case DrawingCommandKind.Transform:
                canvas.Transform(Matrix);
                break;
            case DrawingCommandKind.ClipRect:
                canvas.ClipRect(Rect);
                break;
            case DrawingCommandKind.ClipPath:
                canvas.ClipPath(Path!);
                break;
            case DrawingCommandKind.PushLayer:
                canvas.PushLayer(Layer);
                break;
            case DrawingCommandKind.PopLayer:
                canvas.PopLayer();
                break;
            case DrawingCommandKind.Clear:
                canvas.Clear(Color);
                break;
            case DrawingCommandKind.FillRect:
                canvas.FillRect(Rect, Brush!);
                break;
            case DrawingCommandKind.StrokeRect:
                if (cachedMesh is not null)
                {
                    canvas.StrokePath(cachedPath!, Brush!, Stroke!, cachedMesh);
                }
                else
                {
                    canvas.StrokeRect(Rect, Brush!, Stroke!);
                }

                break;
            case DrawingCommandKind.FillRoundedRect:
                if (cachedMesh is not null)
                {
                    canvas.FillPath(cachedPath!, Brush!, cachedMesh);
                }
                else
                {
                    canvas.FillRoundedRect(RoundedRect, Brush!);
                }

                break;
            case DrawingCommandKind.StrokeRoundedRect:
                if (cachedMesh is not null)
                {
                    canvas.StrokePath(cachedPath!, Brush!, Stroke!, cachedMesh);
                }
                else
                {
                    canvas.StrokeRoundedRect(RoundedRect, Brush!, Stroke!);
                }

                break;
            case DrawingCommandKind.FillEllipse:
                if (cachedMesh is not null)
                {
                    canvas.FillPath(cachedPath!, Brush!, cachedMesh);
                }
                else
                {
                    canvas.FillEllipse(Ellipse, Brush!);
                }

                break;
            case DrawingCommandKind.StrokeEllipse:
                if (cachedMesh is not null)
                {
                    canvas.StrokePath(cachedPath!, Brush!, Stroke!, cachedMesh);
                }
                else
                {
                    canvas.StrokeEllipse(Ellipse, Brush!, Stroke!);
                }

                break;
            case DrawingCommandKind.DrawLine:
                if (cachedMesh is not null)
                {
                    canvas.StrokePath(cachedPath!, Brush!, Stroke!, cachedMesh);
                }
                else
                {
                    canvas.DrawLine(First, Second, Brush!, Stroke!);
                }

                break;
            case DrawingCommandKind.FillPath:
                canvas.FillPath(Path!, Brush!, cachedMesh);
                break;
            case DrawingCommandKind.StrokePath:
                canvas.StrokePath(Path!, Brush!, Stroke!, cachedMesh);
                break;
            case DrawingCommandKind.DrawImage:
                canvas.DrawImage(Image!, Source, Rect, Value);
                break;
            case DrawingCommandKind.DrawGlyphRun:
                canvas.DrawGlyphRun(GlyphRun!, First, Brush!);
                break;
            case DrawingCommandKind.DrawDisplayList:
                canvas.DrawDisplayList(DisplayList!);
                break;
        }
    }
}
