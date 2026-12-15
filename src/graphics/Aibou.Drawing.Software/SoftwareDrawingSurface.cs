using Aibou.Surfaces;

namespace Aibou.Drawing.Software;

/// <summary>A CPU-backed surface that renders directly into its premultiplied pixel buffer.</summary>
public sealed class SoftwareDrawingSurface : PixelSurface, IDrawingSurface
{
    private readonly SoftwareDrawingDevice _device;
    private bool _needsRedraw = true;
    private bool _disposed;

    /// <summary>Creates a surface whose drawing target wraps its pixel buffer without copying.</summary>
    public SoftwareDrawingSurface(SoftwareDrawingDevice device, SurfaceId id, string name, int width, int height)
        : base(id, name, width, height, SurfaceAlphaMode.Premultiplied)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        Target = CreateTarget();
    }

    /// <summary>Gets the software drawing target over this surface's pixel storage.</summary>
    public SoftwareDrawingTarget Target { get; private set; }

    /// <summary>Gets whether this surface has been invalidated and needs rendering.</summary>
    public bool NeedsRedraw => _needsRedraw;

    /// <summary>Marks the surface for redraw.</summary>
    public void Invalidate()
    {
        ThrowIfDisposed();
        _needsRedraw = true;
    }

    /// <summary>Renders the callback only when invalidated and propagates its conservative dirty bounds.</summary>
    /// <returns><see langword="true"/> if drawing was performed.</returns>
    public bool Render(Action<IDrawingCanvas> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ThrowIfDisposed();
        if (!_needsRedraw)
        {
            return false;
        }

        EnsureTarget();
        try
        {
            using (SoftwareDrawingCanvas canvas = _device.BeginDraw(Target))
            {
                draw(canvas);
            }
        }
        catch
        {
            _needsRedraw = true;
            throw;
        }

        _needsRedraw = false;
        if (Target.ConsumeDirtyBounds() is DrawingRect dirty)
        {
            int left = Math.Clamp((int)MathF.Floor(dirty.X), 0, Width);
            int top = Math.Clamp((int)MathF.Floor(dirty.Y), 0, Height);
            int right = Math.Clamp((int)MathF.Ceiling(dirty.X + dirty.Width), 0, Width);
            int bottom = Math.Clamp((int)MathF.Ceiling(dirty.Y + dirty.Height), 0, Height);
            if (right > left && bottom > top)
            {
                MarkDirty(new SurfaceDirtyRect(left, top, right - left, bottom - top));
            }
        }

        return true;
    }

    /// <summary>Replays the display list only when invalidated and propagates its conservative dirty bounds.</summary>
    /// <returns><see langword="true"/> if drawing was performed.</returns>
    public bool Render(DrawingDisplayList displayList)
    {
        ArgumentNullException.ThrowIfNull(displayList);
        return Render(canvas => canvas.DrawDisplayList(displayList));
    }

    /// <summary>Resizes the surface and recreates its target over the new pixel buffer.</summary>
    public new void Resize(int width, int height)
    {
        ThrowIfDisposed();
        base.Resize(width, height);
        RecreateTarget();
        _needsRedraw = true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Target.Dispose();
    }

    private SoftwareDrawingTarget CreateTarget() =>
        _device.CreateTargetFromBuffer(WritableRgba8Memory, Width, Height, checked(Width * 4),
            DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied);

    private void EnsureTarget()
    {
        if (Target.Width != Width || Target.Height != Height)
        {
            RecreateTarget();
        }
    }

    private void RecreateTarget()
    {
        Target.Dispose();
        Target = CreateTarget();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
