using System.Runtime.InteropServices;
using Aibou.Drawing;
using Aibou.Drawing.Gpu;
using Aibou.Rendering;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using StbImageSharp;
using Alpha = Avalonia.Platform.AlphaFormat;

namespace Aibou.Avalonia.Rhi;

internal sealed class RhiBitmap : IWriteableBitmapImpl, IRenderTargetBitmapImpl, IDrawingContextLayerImpl
{
    private readonly RhiPresenter _presenter;
    private byte[]? _pixels;
    private IDrawingImage? _image;
    private bool _disposed;
    public PixelSize PixelSize { get; }
    public Vector Dpi { get; }
    public int Version { get; private set; }
    public PixelFormat? Format { get; }
    public Alpha? AlphaFormat { get; }
    public bool CanBlit => true;
    public bool IsCorrupted => _disposed || _presenter.IsLost;
    private int Stride => checked(PixelSize.Width * 4);

    public RhiBitmap(RhiPresenter presenter, PixelSize size, Vector dpi, PixelFormat format, Alpha alpha, byte[]? pixels = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size.Height);
        if (format != PixelFormat.Rgba8888 && format != PixelFormat.Bgra8888)
        {
            throw new ArgumentException("Use an RGBA8888 or BGRA8888 bitmap.", nameof(format));
        }
        _presenter = presenter;
        PixelSize = size;
        Dpi = dpi;
        Format = format;
        AlphaFormat = alpha;
        _pixels = pixels;
    }

    public static RhiBitmap Load(RhiPresenter presenter, Stream stream)
    {
        var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        return new(presenter, new(image.Width, image.Height), new(96, 96), PixelFormat.Rgba8888, Alpha.Unpremul, image.Data);
    }

    private byte[] Pixels
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_pixels is null)
            {
                var data = new byte[checked(Stride * PixelSize.Height)];
                if (_image is GpuDrawingTarget target && !_presenter.ReadPixels(target, data))
                {
                    throw new InvalidOperationException("This device does not support synchronous render-target readback.");
                }
                _pixels = data;
            }
            return _pixels;
        }
    }

    private byte[] Rgba(bool premultiply)
    {
        byte[] result = (byte[])Pixels.Clone();
        for (int i = 0; i < result.Length; i += 4)
        {
            if (Format == PixelFormat.Bgra8888)
            {
                (result[i], result[i + 2]) = (result[i + 2], result[i]);
            }
            int a = result[i + 3];
            if (AlphaFormat == Alpha.Opaque)
            {
                result[i + 3] = 255;
            }
            else if (premultiply != (AlphaFormat == Alpha.Premul))
            {
                for (int j = i; j < i + 3; j++)
                {
                    result[j] = premultiply ? (byte)((result[j] * a + 127) / 255) :
                        (byte)(a == 0 ? 0 : Math.Min(255, (result[j] * 255 + a / 2) / a));
                }
            }
        }
        return result;
    }

    public IDrawingImage Image => _image ??= _presenter.Drawing.CreateImage(PixelSize.Width, PixelSize.Height,
        DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied, Rgba(true));

    public RhiBitmap Resize(int? width, int? height, BitmapInterpolationMode mode)
    {
        int w = width ?? Math.Max(1, (int)Math.Round(height!.Value * (double)PixelSize.Width / PixelSize.Height));
        int h = height ?? Math.Max(1, (int)Math.Round(width!.Value * (double)PixelSize.Height / PixelSize.Width));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(w);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(h);
        byte[] output = new byte[checked(w * h * 4)];
        byte[] input = Rgba(true);
        for (int y = 0; y < h; y++)
        {
            double sy = Math.Clamp((y + 0.5) * PixelSize.Height / h - 0.5, 0, PixelSize.Height - 1);
            int y0 = (int)sy;
            int y1 = Math.Min(y0 + 1, PixelSize.Height - 1);
            for (int x = 0; x < w; x++)
            {
                double sx = Math.Clamp((x + 0.5) * PixelSize.Width / w - 0.5, 0, PixelSize.Width - 1);
                int offset = (y * w + x) * 4;
                if (mode == BitmapInterpolationMode.None)
                {
                    input.AsSpan((int)Math.Round(sy) * Stride + (int)Math.Round(sx) * 4, 4).CopyTo(output.AsSpan(offset));
                    continue;
                }
                int x0 = (int)sx;
                int x1 = Math.Min(x0 + 1, PixelSize.Width - 1);
                for (int c = 0; c < 4; c++)
                {
                    double p = double.Lerp(input[y0 * Stride + x0 * 4 + c], input[y0 * Stride + x1 * 4 + c], sx - x0);
                    double q = double.Lerp(input[y1 * Stride + x0 * 4 + c], input[y1 * Stride + x1 * 4 + c], sx - x0);
                    output[offset + c] = (byte)Math.Round(double.Lerp(p, q, sy - y0));
                }
            }
        }
        return new(_presenter, new(w, h), Dpi, PixelFormat.Rgba8888, Alpha.Premul, output);
    }

    public void Save(Stream stream, BitmapEncoderOptions? options) =>
        PngEncoder.WriteRgba(stream, (uint)PixelSize.Width, (uint)PixelSize.Height, Rgba(false), false);

    public ILockedFramebuffer Lock() => new Framebuffer(this);
    private sealed class Framebuffer(RhiBitmap owner) : ILockedFramebuffer
    {
        private GCHandle _pin = GCHandle.Alloc(owner.Pixels, GCHandleType.Pinned);
        public nint Address => _pin.AddrOfPinnedObject();
        public PixelSize Size => owner.PixelSize;
        public int RowBytes => owner.Stride;
        public Vector Dpi => owner.Dpi;
        public PixelFormat Format => owner.Format!.Value;
        public Alpha AlphaFormat => owner.AlphaFormat!.Value;
        public void Dispose()
        {
            if (_pin.IsAllocated)
            {
                _pin.Free();
                owner._image?.Dispose();
                owner._image = null;
                owner.Version++;
            }
        }
    }

    public void Blit(IDrawingContextImpl context)
    {
        var rect = new Rect(0, 0, PixelSize.Width, PixelSize.Height);
        context.DrawBitmap(this, 1, rect, rect);
    }
    public IDrawingContextImpl CreateDrawingContext() => new CanvasContext(_presenter, PixelSize, Dpi.X / 96, Render);
    private void Render(DrawingDisplayList list)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_image is not GpuDrawingTarget target)
        {
            _image?.Dispose();
            target = (GpuDrawingTarget)_presenter.Drawing.CreateTarget(PixelSize.Width, PixelSize.Height);
            _image = target;
        }
        _presenter.RenderOffscreen(target, list);
        _pixels = null;
        Version++;
    }
    public void Dispose()
    {
        _disposed = true;
        _image?.Dispose();
        _image = null;
        _pixels = null;
    }
}
