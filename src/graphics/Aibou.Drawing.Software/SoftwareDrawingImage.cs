using System.Runtime.InteropServices;

namespace Aibou.Drawing.Software;

/// <summary>Portable managed pixel image with caller-owned or internally allocated storage.</summary>
public sealed class SoftwareDrawingImage : IDrawingImage
{
    private bool _disposed;

    /// <summary>Allocates an image with tightly packed rows.</summary>
    public SoftwareDrawingImage(int width, int height, DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
        : this(new byte[GetRequiredLength(width, height, format, width * BytesPerPixel(format))], width, height, width * BytesPerPixel(format), format, alphaMode) { }

    /// <summary>Wraps caller-owned memory without copying it.</summary>
    public SoftwareDrawingImage(Memory<byte> buffer, int width, int height, int rowStrideBytes, DrawingPixelFormat format = DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode alphaMode = DrawingAlphaMode.Premultiplied)
    {
        int minimumStride = checked(width * BytesPerPixel(format));
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Image dimensions must be positive.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(rowStrideBytes, minimumStride);
        if (buffer.Length < GetRequiredLength(width, height, format, rowStrideBytes))
        {
            throw new ArgumentException("The pixel buffer is too small.", nameof(buffer));
        }

        Width = width;
        Height = height;
        RowStrideBytes = rowStrideBytes;
        PixelFormat = format;
        AlphaMode = alphaMode;
        Buffer = buffer;
    }

    /// <inheritdoc />
    public int Width { get; }
    /// <inheritdoc />
    public int Height { get; }
    /// <inheritdoc />
    public DrawingPixelFormat PixelFormat { get; }
    /// <inheritdoc />
    public DrawingAlphaMode AlphaMode { get; }
    /// <summary>Gets the number of bytes between successive rows.</summary>
    public int RowStrideBytes { get; }
    /// <summary>Gets the wrapped pixel memory.</summary>
    public Memory<byte> Buffer { get; }
    /// <summary>Gets whether this image still accepts operations.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Updates a rectangular region from caller-provided pixels.</summary>
    public void UpdateRegion(DrawingRect region, ReadOnlySpan<byte> pixels, int rowStrideBytes, DrawingPixelFormat sourceFormat, DrawingAlphaMode sourceAlphaMode)
    {
        ThrowIfDisposed();
        int x = (int)MathF.Floor(region.X), y = (int)MathF.Floor(region.Y);
        int width = (int)MathF.Ceiling(region.X + region.Width) - x, height = (int)MathF.Ceiling(region.Y + region.Height) - y;
        if (x < 0 || y < 0 || width < 0 || height < 0 || x + width > Width || y + height > Height)
        {
            throw new ArgumentOutOfRangeException(nameof(region));
        }

        int sourceBpp = BytesPerPixel(sourceFormat);
        if (rowStrideBytes < width * sourceBpp || pixels.Length < GetRequiredLength(width, height, sourceFormat, rowStrideBytes))
        {
            throw new ArgumentException("The source region buffer is too small.", nameof(pixels));
        }

        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<byte> source = pixels.Slice(row * rowStrideBytes, width * sourceBpp);
            Span<byte> destination = Buffer.Span.Slice((y + row) * RowStrideBytes + x * BytesPerPixel(PixelFormat), width * BytesPerPixel(PixelFormat));
            for (int column = 0; column < width; column++)
            {
                SoftwarePixelCodec.Convert(source.Slice(column * sourceBpp, sourceBpp), sourceFormat, sourceAlphaMode,
                    destination.Slice(column * BytesPerPixel(PixelFormat), BytesPerPixel(PixelFormat)), PixelFormat, AlphaMode);
            }
        }
    }

    /// <summary>Copies a region between images, handling overlap in any direction.</summary>
    public void Blit(SoftwareDrawingImage source, DrawingRect sourceRegion, int destinationX, int destinationY)
    {
        ArgumentNullException.ThrowIfNull(source);
        ThrowIfDisposed();
        source.ThrowIfDisposed();
        int sx = (int)sourceRegion.X, sy = (int)sourceRegion.Y;
        int width = (int)sourceRegion.Width, height = (int)sourceRegion.Height;
        if (sx < 0 || sy < 0 || width < 0 || height < 0 || sx + width > source.Width || sy + height > source.Height ||
            destinationX < 0 || destinationY < 0 || destinationX + width > Width || destinationY + height > Height)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceRegion));
        }

        if (StorageAliases(source, this) && (!source.Buffer.Equals(Buffer) || source.PixelFormat != PixelFormat || source.AlphaMode != AlphaMode))
        {
            using SoftwareDrawingImage snapshot = new(source.Buffer.ToArray(), source.Width, source.Height, source.RowStrideBytes, source.PixelFormat, source.AlphaMode);
            Blit(snapshot, sourceRegion, destinationX, destinationY);
            return;
        }
        int sourceBpp = BytesPerPixel(source.PixelFormat), destinationBpp = BytesPerPixel(PixelFormat);
        bool sameStorage = StorageAliases(source, this);
        bool reverseRows = sameStorage && destinationY > sy && destinationY < sy + height;
        bool reverseColumns = sameStorage && destinationX > sx && destinationX < sx + width;
        for (int rowIndex = 0; rowIndex < height; rowIndex++)
        {
            int row = reverseRows ? height - 1 - rowIndex : rowIndex;
            for (int columnIndex = 0; columnIndex < width; columnIndex++)
            {
                int column = reverseColumns ? width - 1 - columnIndex : columnIndex;
                ReadOnlySpan<byte> from = source.Buffer.Span.Slice((sy + row) * source.RowStrideBytes + (sx + column) * sourceBpp, sourceBpp);
                Span<byte> to = Buffer.Span.Slice((destinationY + row) * RowStrideBytes + (destinationX + column) * destinationBpp, destinationBpp);
                if (sameStorage && source.PixelFormat == PixelFormat && source.AlphaMode == AlphaMode)
                {
                    from.CopyTo(to);
                }
                else
                {
                    SoftwarePixelCodec.Convert(from, source.PixelFormat, source.AlphaMode, to, PixelFormat, AlphaMode);
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;

    internal void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    internal static bool StorageAliases(SoftwareDrawingImage first, SoftwareDrawingImage second)
    {
        if (first.Buffer.Equals(second.Buffer))
        {
            return true;
        }

        if (!MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)first.Buffer, out ArraySegment<byte> firstSegment) ||
            !MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)second.Buffer, out ArraySegment<byte> secondSegment) ||
            !ReferenceEquals(firstSegment.Array, secondSegment.Array))
        {
            return false;
        }

        int firstEnd = firstSegment.Offset + firstSegment.Count;
        int secondEnd = secondSegment.Offset + secondSegment.Count;
        return firstSegment.Offset < secondEnd && secondSegment.Offset < firstEnd;
    }

    internal static int BytesPerPixel(DrawingPixelFormat format) => format == DrawingPixelFormat.A8Unorm ? 1 : 4;
    internal static int GetRequiredLength(int width, int height, DrawingPixelFormat format, int stride) =>
        checked((height - 1) * stride + width * BytesPerPixel(format));
}
