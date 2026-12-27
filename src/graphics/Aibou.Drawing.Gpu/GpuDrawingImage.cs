using Aibou.RHI;

namespace Aibou.Drawing.Gpu;

/// <summary>A drawing image backed by an RHI texture.</summary>
public sealed class GpuDrawingImage : IDrawingImage
{
    private readonly IRHIDevice _device;
    private readonly bool _ownsTexture;
    private bool _disposed;

    /// <summary>Wraps a texture for drawing.</summary>
    public GpuDrawingImage(IRHIDevice device, RHITextureHandle texture, int width, int height, bool ownsTexture = false,
        DrawingPixelFormat pixelFormat = DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (!texture.IsValid)
        {
            throw new ArgumentException("A valid texture handle is required.", nameof(texture));
        }

        _device = device;
        TextureHandle = texture;
        Width = width;
        Height = height;
        _ownsTexture = ownsTexture;
        PixelFormat = pixelFormat;
        AlphaMode = alphaMode;
    }

    /// <summary>Gets the underlying texture handle.</summary>
    public RHITextureHandle TextureHandle { get; }
    /// <summary>Gets whether this image destroys its texture on disposal.</summary>
    public bool OwnsTexture => _ownsTexture;
    /// <inheritdoc />
    public int Width { get; }
    /// <inheritdoc />
    public int Height { get; }
    /// <inheritdoc />
    public DrawingPixelFormat PixelFormat { get; }
    /// <inheritdoc />
    public DrawingAlphaMode AlphaMode { get; }

    /// <summary>Uploads a pixel region into this image.</summary>
    public void UploadRegion(ReadOnlySpan<byte> pixels, int x, int y, int width, int height, int rowStrideBytes = 0)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (x + width > Width || y + height > Height)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        _device.UploadTextureRegion2D(TextureHandle, pixels, (uint)x, (uint)y, (uint)width, (uint)height,
            rowStrideBytes <= 0 ? 0u : (uint)rowStrideBytes);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsTexture)
        {
            _device.DestroyTexture(TextureHandle);
        }
    }
}
