namespace Aibou.Drawing.Software;

/// <summary>Creates managed software drawing images, targets, and canvases.</summary>
public sealed class SoftwareDrawingDevice : IDrawingDevice
{
    private readonly List<byte[]> _scratch = [];
    private bool _disposed;

    /// <summary>Gets or sets the optional display-list path geometry cache used during replay.</summary>
    public DrawingDisplayListCache? DisplayListCache { get; set; }
    /// <summary>Gets the bounded glyph-outline cache used during text drawing.</summary>
    public DrawingGlyphCache GlyphCache { get; } = new();

    /// <inheritdoc />
    public IDrawingTarget CreateTarget(int width, int height, DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
    {
        ThrowIfDisposed();
        return new SoftwareDrawingTarget(new SoftwareDrawingImage(width, height, format, alphaMode), this);
    }

    /// <summary>Creates a target wrapping caller-owned storage without copying it.</summary>
    public SoftwareDrawingTarget CreateTargetFromBuffer(Memory<byte> buffer, int width, int height, int rowStrideBytes,
        DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
    {
        ThrowIfDisposed();
        return new SoftwareDrawingTarget(new SoftwareDrawingImage(buffer, width, height, rowStrideBytes, format, alphaMode), this);
    }

    /// <inheritdoc />
    public IDrawingImage CreateImage(int width, int height, DrawingPixelFormat format, DrawingAlphaMode alphaMode, ReadOnlySpan<byte> pixels = default, int rowStrideBytes = 0)
    {
        ThrowIfDisposed();
        int stride = rowStrideBytes == 0 ? checked(width * SoftwareDrawingImage.BytesPerPixel(format)) : rowStrideBytes;
        SoftwareDrawingImage image = new(width, height, format, alphaMode);
        if (!pixels.IsEmpty)
        {
            if (pixels.Length < SoftwareDrawingImage.GetRequiredLength(width, height, format, stride))
            {
                throw new ArgumentException("The pixel data is too small.", nameof(pixels));
            }

            int rowBytes = checked(width * SoftwareDrawingImage.BytesPerPixel(format));
            for (int y = 0; y < height; y++)
            {
                pixels.Slice(y * stride, rowBytes).CopyTo(image.Buffer.Span.Slice(y * image.RowStrideBytes, rowBytes));
            }
        }
        return image;
    }

    /// <summary>Starts immediate drawing into a software target.</summary>
    public SoftwareDrawingCanvas BeginDraw(IDrawingTarget target)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(target);
        if (target is not SoftwareDrawingTarget softwareTarget)
        {
            throw new ArgumentException("The target is not a software target.", nameof(target));
        }

        softwareTarget.ThrowIfDisposed();
        return new SoftwareDrawingCanvas(softwareTarget, this);
    }

    IDrawingCanvas IDrawingDevice.BeginDraw(IDrawingTarget target) => BeginDraw(target);

    internal byte[] Rent(int minimumLength)
    {
        int bestIndex = -1;
        int bestLength = int.MaxValue;
        for (int i = 0; i < _scratch.Count; i++)
        {
            int length = _scratch[i].Length;
            if (length >= minimumLength && length < bestLength)
            {
                bestIndex = i;
                bestLength = length;
            }
        }
        if (bestIndex >= 0)
        {
            byte[] candidate = _scratch[bestIndex];
            int last = _scratch.Count - 1;
            _scratch[bestIndex] = _scratch[last];
            _scratch.RemoveAt(last);
            return candidate;
        }
        return new byte[minimumLength];
    }

    internal void Return(byte[] buffer)
    {
        if (!_disposed && _scratch.Count < 8)
        {
            _scratch.Add(buffer);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _scratch.Clear();
        GlyphCache.Dispose();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
