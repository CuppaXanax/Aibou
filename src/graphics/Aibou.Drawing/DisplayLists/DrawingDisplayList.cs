using System.Numerics;

namespace Aibou.Drawing;

/// <summary>An immutable reusable sequence of recorded drawing operations.</summary>
public sealed class DrawingDisplayList
{
    private readonly DrawingCommand[] _commands;
    internal DrawingDisplayList(DrawingCommand[] commands, DrawingRect bounds)
    {
        _commands = commands;
        Bounds = bounds;
    }
    /// <summary>Gets the conservative bounds of recorded operations.</summary>
    public DrawingRect Bounds { get; }
    /// <summary>Gets the number of recorded operations.</summary>
    public int CommandCount => _commands.Length;
    internal DrawingCommand GetCommand(int index) => _commands[index];

    /// <summary>Replays operations using an external transform and opacity.</summary>
    public void Replay(IDrawingCanvas canvas, Matrix3x2 transform, float opacity = 1)
        => ReplayCore(canvas, transform, opacity, null);

    /// <summary>Replays operations using cached path geometry and an external transform and opacity.</summary>
    public void Replay(IDrawingCanvas canvas, DrawingDisplayListCache cache, Matrix3x2 transform, float opacity = 1)
    {
        ArgumentNullException.ThrowIfNull(cache);
        ReplayCore(canvas, transform, opacity, cache);
    }

    private void ReplayCore(IDrawingCanvas canvas, Matrix3x2 transform, float opacity, DrawingDisplayListCache? cache)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        canvas.Save();
        try
        {
            canvas.Transform(transform);
            float old = canvas.Opacity;
            canvas.Opacity = old * opacity;
            DrawingDisplayListCache.ReplayEntry? entry = cache?.BeginReplay(this);
            for (int i = 0; i < _commands.Length; i++)
            {
                DrawingCommand command = _commands[i];
                DrawingPath? path = DrawingDisplayListCache.GetPath(entry, i);
                DrawingMesh2D? mesh = path is null
                    ? null
                    : DrawingDisplayListCache.GetMesh(entry, i, command.UsesStrokeGeometry);
                command.Replay(canvas, transform, path, mesh);
            }
            canvas.Opacity = old;
        }
        finally { canvas.Restore(); }
    }
    /// <summary>Replays operations without an additional transform.</summary>
    public void Replay(IDrawingCanvas canvas) => Replay(canvas, Matrix3x2.Identity);
}

