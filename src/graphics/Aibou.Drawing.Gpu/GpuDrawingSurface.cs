using Aibou.Surfaces;

namespace Aibou.Drawing.Gpu;

/// <summary>A GPU-backed surface rendered directly to a texture without allocating or reading back CPU pixels.</summary>
public sealed class GpuDrawingSurface : IGpuSurface, IDrawingSurface
{
    private SurfaceDirtyRect _dirtyRect;
    private bool _needsRedraw = true;
    private bool _hasFocus;
    private bool _disposed;

    /// <summary>Creates a surface and its owned GPU drawing target.</summary>
    public GpuDrawingSurface(GpuDrawingDevice device, SurfaceId id, string name, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Id = id;
        Name = name;
        Target = (GpuDrawingTarget)device.CreateTarget(width, height, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied);
    }

    /// <summary>Gets the owned GPU drawing target.</summary>
    public GpuDrawingTarget Target { get; }

    /// <inheritdoc />
    public SurfaceId Id { get; }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public int Width => Target.Width;

    /// <inheritdoc />
    public int Height => Target.Height;

    /// <inheritdoc />
    public SurfaceAlphaMode AlphaMode => SurfaceAlphaMode.Premultiplied;

    /// <inheritdoc />
    public ulong Version { get; private set; }

    /// <inheritdoc />
    public bool IsDirty => !_dirtyRect.IsEmpty;

    /// <inheritdoc />
    public bool HasGpuTexture => !_disposed && Target.TextureHandle.IsValid;

    /// <inheritdoc />
    public uint GpuTextureId => Target.TextureHandle.Value;

    /// <summary>Gets whether this surface has been invalidated and needs rendering.</summary>
    public bool NeedsRedraw => _needsRedraw;

    /// <summary>Gets or sets the pointer event callback.</summary>
    public Action<SurfacePointerEvent>? PointerEventHandler { get; set; }

    /// <summary>Gets or sets the focus change callback.</summary>
    public Action<bool>? FocusChangedHandler { get; set; }

    /// <summary>Gets or sets the keyboard event callback.</summary>
    public Action<SurfaceKeyEvent>? KeyEventHandler { get; set; }

    /// <summary>Gets or sets the text/IME input callback.</summary>
    public Action<SurfaceTextInputEvent>? TextInputHandler { get; set; }

    /// <summary>Gets whether this surface currently holds compositor focus.</summary>
    public bool HasFocus => _hasFocus;

    /// <inheritdoc />
    public ReadOnlySpan<byte> ReadRgba8Pixels() => ReadOnlySpan<byte>.Empty;

    /// <summary>Marks the full surface for redraw.</summary>
    public void Invalidate()
    {
        ThrowIfDisposed();
        _needsRedraw = true;
        MarkDirty(new SurfaceDirtyRect(0, 0, Width, Height));
        Version++;
    }

    /// <summary>Renders the callback only when invalidated.</summary>
    /// <returns><see langword="true"/> if drawing was performed.</returns>
    public bool Render(Action<IDrawingCanvas> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ThrowIfDisposed();
        if (!_needsRedraw)
        {
            return false;
        }

        try
        {
            using (GpuDrawingCanvas canvas = (GpuDrawingCanvas)Target.CreateCanvas())
            {
                draw(canvas);
                canvas.PrepareTargetForSampling();
            }
        }
        catch
        {
            _needsRedraw = true;
            throw;
        }

        _needsRedraw = false;
        MarkDirty(new SurfaceDirtyRect(0, 0, Width, Height));
        Version++;
        return true;
    }

    /// <summary>Replays the display list only when invalidated.</summary>
    /// <returns><see langword="true"/> if drawing was performed.</returns>
    public bool Render(DrawingDisplayList displayList)
    {
        ArgumentNullException.ThrowIfNull(displayList);
        return Render(canvas => canvas.DrawDisplayList(displayList));
    }

    /// <inheritdoc />
    public SurfaceDirtyRect ConsumeDirtyRect()
    {
        SurfaceDirtyRect result = _dirtyRect;
        _dirtyRect = SurfaceDirtyRect.Empty;
        return result;
    }

    /// <inheritdoc />
    public bool TryConsumeDirtyRect(out SurfaceDirtyRect rect)
    {
        rect = ConsumeDirtyRect();
        return !rect.IsEmpty;
    }

    /// <inheritdoc />
    public void HandlePointerEvent(in SurfacePointerEvent pointerEvent) => PointerEventHandler?.Invoke(pointerEvent);

    /// <inheritdoc />
    public void HandleFocusChanged(bool hasFocus)
    {
        if (_hasFocus == hasFocus)
        {
            return;
        }

        _hasFocus = hasFocus;
        FocusChangedHandler?.Invoke(hasFocus);
    }

    /// <inheritdoc />
    public void HandleKeyEvent(in SurfaceKeyEvent keyEvent) => KeyEventHandler?.Invoke(keyEvent);

    /// <inheritdoc />
    public void HandleTextInput(in SurfaceTextInputEvent textEvent) => TextInputHandler?.Invoke(textEvent);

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

    private void MarkDirty(SurfaceDirtyRect rect) => _dirtyRect = _dirtyRect.Union(rect);

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
