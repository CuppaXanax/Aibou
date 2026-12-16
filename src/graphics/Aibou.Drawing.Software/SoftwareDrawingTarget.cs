namespace Aibou.Drawing.Software;

/// <summary>A CPU-readable and writable software drawing target.</summary>
public sealed class SoftwareDrawingTarget : IDrawingTarget
{
    private bool _disposed;
    private DrawingRect? _dirtyBounds;
    private readonly SoftwareDrawingDevice? _device;

    /// <summary>Creates a target over the supplied image.</summary>
    public SoftwareDrawingTarget(SoftwareDrawingImage image) : this(image, null) { }

    internal SoftwareDrawingTarget(SoftwareDrawingImage image, SoftwareDrawingDevice? device)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        _device = device;
    }

    /// <summary>Gets the underlying image and its pixel memory.</summary>
    public SoftwareDrawingImage Image { get; }
    /// <inheritdoc />
    public int Width => Image.Width;
    /// <inheritdoc />
    public int Height => Image.Height;
    /// <inheritdoc />
    public DrawingPixelFormat PixelFormat => Image.PixelFormat;
    /// <inheritdoc />
    public DrawingAlphaMode AlphaMode => Image.AlphaMode;
    /// <inheritdoc />
    public DrawingTargetCapabilities Capabilities => DrawingTargetCapabilities.CpuRead | DrawingTargetCapabilities.CpuWrite |
        DrawingTargetCapabilities.Readback | DrawingTargetCapabilities.RegionUpdate;
    /// <summary>Gets the conservative bounds modified since the last consume.</summary>
    public DrawingRect? DirtyBounds => _dirtyBounds;

    /// <inheritdoc />
    public IDrawingCanvas CreateCanvas() => new SoftwareDrawingCanvas(this, _device);

    /// <inheritdoc />
    public bool TryReadPixels(Span<byte> destination, int rowStrideBytes)
    {
        ThrowIfDisposed();
        int rowBytes = checked(Width * SoftwareDrawingImage.BytesPerPixel(PixelFormat));
        if (rowStrideBytes < rowBytes || destination.Length < SoftwareDrawingImage.GetRequiredLength(Width, Height, PixelFormat, rowStrideBytes))
        {
            return false;
        }

        for (int y = 0; y < Height; y++)
        {
            Image.Buffer.Span.Slice(y * Image.RowStrideBytes, rowBytes).CopyTo(destination.Slice(y * rowStrideBytes, rowBytes));
        }

        return true;
    }

    /// <summary>Updates a target region and adds its bounds to the dirty region.</summary>
    public void UpdateRegion(DrawingRect region, ReadOnlySpan<byte> pixels, int rowStrideBytes, DrawingPixelFormat sourceFormat, DrawingAlphaMode sourceAlphaMode)
    {
        ThrowIfDisposed();
        Image.UpdateRegion(region, pixels, rowStrideBytes, sourceFormat, sourceAlphaMode);
        int left = (int)MathF.Floor(region.X), top = (int)MathF.Floor(region.Y);
        int right = (int)MathF.Ceiling(region.X + region.Width), bottom = (int)MathF.Ceiling(region.Y + region.Height);
        MarkDirty(new DrawingRect(left, top, right - left, bottom - top));
    }

    /// <summary>Returns and clears the accumulated dirty bounds.</summary>
    public DrawingRect? ConsumeDirtyBounds()
    {
        ThrowIfDisposed();
        DrawingRect? result = _dirtyBounds;
        _dirtyBounds = null;
        return result;
    }

    internal void MarkDirty(DrawingRect bounds)
    {
        float left = Math.Clamp(bounds.X, 0, Width), top = Math.Clamp(bounds.Y, 0, Height);
        float right = Math.Clamp(bounds.X + bounds.Width, 0, Width), bottom = Math.Clamp(bounds.Y + bounds.Height, 0, Height);
        if (right <= left || bottom <= top)
        {
            return;
        }

        DrawingRect clipped = new(left, top, right - left, bottom - top);
        if (_dirtyBounds is not DrawingRect old)
        {
            _dirtyBounds = clipped;
        }
        else
        {
            float x = MathF.Min(old.X, clipped.X), y = MathF.Min(old.Y, clipped.Y);
            _dirtyBounds = new DrawingRect(x, y, MathF.Max(old.X + old.Width, clipped.X + clipped.Width) - x, MathF.Max(old.Y + old.Height, clipped.Y + clipped.Height) - y);
        }
    }

    internal void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Image.ThrowIfDisposed();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Image.Dispose();
    }
}
