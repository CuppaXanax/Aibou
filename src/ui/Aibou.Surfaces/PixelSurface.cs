namespace Aibou.Surfaces;

/// <summary>
/// CPU-backed RGBA8 <see cref="ISurface"/> implementation with dirty-rectangle union tracking and pointer event routing.
/// </summary>
public class PixelSurface : ISurface
{
    private byte[] _pixels;
    private SurfaceDirtyRect _dirtyRect;

    /// <summary>
    /// Initializes a new <see cref="PixelSurface"/> with the specified identifier, name, and pixel dimensions.
    /// </summary>
    /// <param name="id">The unique surface identifier.</param>
    /// <param name="name">The diagnostic name of the surface.</param>
    /// <param name="width">Initial width in pixels; must be positive.</param>
    /// <param name="height">Initial height in pixels; must be positive.</param>
    public PixelSurface(SurfaceId id, string name, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        Id = id;
        Name = name;
        Width = width;
        Height = height;
        _pixels = new byte[checked(width * height * 4)];
    }

    /// <inheritdoc />
    public SurfaceId Id { get; }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public int Width { get; private set; }

    /// <inheritdoc />
    public int Height { get; private set; }

    /// <inheritdoc />
    public ulong Version { get; private set; }

    /// <inheritdoc />
    public bool IsDirty => !_dirtyRect.IsEmpty;

    /// <summary>
    /// Gets or sets an optional callback invoked whenever a pointer event is routed to this surface.
    /// </summary>
    public Action<SurfacePointerEvent>? PointerEventHandler { get; set; }

    /// <summary>
    /// Gets or sets an optional callback invoked whenever compositor focus enters or leaves this surface.
    /// </summary>
    public Action<bool>? FocusChangedHandler { get; set; }

    /// <summary>
    /// Gets a value indicating whether this surface currently holds compositor focus.
    /// </summary>
    public bool HasFocus { get; private set; }

    /// <inheritdoc />
    public ReadOnlySpan<byte> ReadRgba8Pixels() => _pixels;

    /// <summary>
    /// Returns a writable span over the tightly packed RGBA8 pixel buffer. Call <see cref="MarkDirty(SurfaceDirtyRect)"/> after writing.
    /// </summary>
    /// <returns>A writable byte span of length <c>Width * Height * 4</c>.</returns>
    public Span<byte> WriteRgba8Pixels() => _pixels;

    /// <summary>
    /// Resizes the backing pixel buffer, clearing its contents and marking the entire surface dirty.
    /// </summary>
    /// <param name="width">New width in pixels; must be positive.</param>
    /// <param name="height">New height in pixels; must be positive.</param>
    public void Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        if (width == Width && height == Height)
        {
            return;
        }

        Width = width;
        Height = height;
        _pixels = new byte[checked(width * height * 4)];
        _dirtyRect = new SurfaceDirtyRect(0, 0, width, height);
        Version++;
    }

    /// <summary>
    /// Fills the entire surface with a packed RGBA8 color (<c>0xRRGGBBAA</c>) and marks the entire surface dirty.
    /// </summary>
    /// <param name="rgba">Packed RGBA8 color where the most significant byte is red and the least significant byte is alpha.</param>
    public void Clear(uint rgba)
    {
        byte r = (byte)(rgba >> 24);
        byte g = (byte)(rgba >> 16);
        byte b = (byte)(rgba >> 8);
        byte a = (byte)rgba;

        byte[] buffer = _pixels;
        for (int i = 0; i < buffer.Length; i += 4)
        {
            buffer[i] = r;
            buffer[i + 1] = g;
            buffer[i + 2] = b;
            buffer[i + 3] = a;
        }

        MarkDirty(new SurfaceDirtyRect(0, 0, Width, Height));
    }

    /// <summary>
    /// Fills a clipped rectangle with a packed RGBA8 color (<c>0xRRGGBBAA</c>) and records it in the dirty region.
    /// </summary>
    /// <param name="x">Left edge in pixels.</param>
    /// <param name="y">Top edge in pixels.</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="rgba">Packed RGBA8 color where the most significant byte is red and the least significant byte is alpha.</param>
    public void FillRect(int x, int y, int width, int height, uint rgba)
    {
        SurfaceDirtyRect clipped = ClipRect(new SurfaceDirtyRect(x, y, width, height));
        if (clipped.IsEmpty)
        {
            return;
        }

        byte r = (byte)(rgba >> 24);
        byte g = (byte)(rgba >> 16);
        byte b = (byte)(rgba >> 8);
        byte a = (byte)rgba;

        byte[] buffer = _pixels;
        int stride = Width * 4;
        int endY = clipped.Bottom;
        int endX = clipped.Right;

        for (int py = clipped.Y; py < endY; py++)
        {
            int rowOffset = py * stride;
            for (int px = clipped.X; px < endX; px++)
            {
                int idx = rowOffset + (px * 4);
                buffer[idx] = r;
                buffer[idx + 1] = g;
                buffer[idx + 2] = b;
                buffer[idx + 3] = a;
            }
        }

        MarkDirty(clipped);
    }

    /// <summary>
    /// Marks the entire surface dirty and increments <see cref="Version"/>.
    /// </summary>
    public void MarkDirty() => MarkDirty(new SurfaceDirtyRect(0, 0, Width, Height));

    /// <summary>
    /// Records a dirty pixel rectangle (clipped to surface bounds) and increments <see cref="Version"/> if non-empty.
    /// </summary>
    /// <param name="rect">The modified pixel region.</param>
    public void MarkDirty(SurfaceDirtyRect rect)
    {
        SurfaceDirtyRect clipped = ClipRect(rect);
        if (clipped.IsEmpty)
        {
            return;
        }

        _dirtyRect = _dirtyRect.Union(clipped);
        Version++;
    }

    /// <inheritdoc />
    public SurfaceDirtyRect ConsumeDirtyRect()
    {
        SurfaceDirtyRect current = _dirtyRect;
        _dirtyRect = SurfaceDirtyRect.Empty;
        return current;
    }

    /// <inheritdoc />
    public void HandlePointerEvent(in SurfacePointerEvent pointerEvent)
    {
        OnPointerEvent(in pointerEvent);
        PointerEventHandler?.Invoke(pointerEvent);
    }

    /// <inheritdoc />
    public void HandleFocusChanged(bool hasFocus)
    {
        if (HasFocus == hasFocus)
        {
            return;
        }

        HasFocus = hasFocus;
        OnFocusChanged(hasFocus);
        FocusChangedHandler?.Invoke(hasFocus);
    }

    /// <summary>
    /// Called when a pointer event is routed to this surface, before invoking <see cref="PointerEventHandler"/>.
    /// </summary>
    /// <param name="pointerEvent">The pointer event in surface-local pixel coordinates.</param>
    protected virtual void OnPointerEvent(in SurfacePointerEvent pointerEvent)
    {
    }

    /// <summary>
    /// Called when compositor focus enters or leaves this surface, before invoking <see cref="FocusChangedHandler"/>.
    /// </summary>
    /// <param name="hasFocus"><see langword="true"/> if focus was gained; <see langword="false"/> if lost.</param>
    protected virtual void OnFocusChanged(bool hasFocus)
    {
    }

    private SurfaceDirtyRect ClipRect(SurfaceDirtyRect rect)
    {
        if (rect.IsEmpty)
        {
            return SurfaceDirtyRect.Empty;
        }

        int x0 = Math.Clamp(rect.X, 0, Width);
        int y0 = Math.Clamp(rect.Y, 0, Height);
        int x1 = Math.Clamp(rect.Right, 0, Width);
        int y1 = Math.Clamp(rect.Bottom, 0, Height);
        return x1 > x0 && y1 > y0
            ? new SurfaceDirtyRect(x0, y0, x1 - x0, y1 - y0)
            : SurfaceDirtyRect.Empty;
    }
}
