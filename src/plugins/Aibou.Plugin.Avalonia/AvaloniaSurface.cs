using Aibou.Surfaces;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using AibouMouseButton = Aibou.Platform.MouseButton;
using AvaloniaMouseButton = Avalonia.Input.MouseButton;

namespace Aibou.Plugin.Avalonia;

/// <summary>
/// Hosts an Avalonia <see cref="Control"/> inside a headless <see cref="Window"/> and rasterizes it into an RGBA8 <see cref="PixelSurface"/>.
/// </summary>
public sealed class AvaloniaSurface : PixelSurface, IDisposable
{
    private readonly Window _window;
    private RenderTargetBitmap? _renderTarget;
    private int _renderTargetWidth;
    private int _renderTargetHeight;
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="AvaloniaSurface"/> hosting <paramref name="content"/> inside a headless Avalonia window.
    /// </summary>
    /// <param name="id">The unique surface identifier.</param>
    /// <param name="name">The diagnostic name of the surface.</param>
    /// <param name="width">Surface width in pixels.</param>
    /// <param name="height">Surface height in pixels.</param>
    /// <param name="content">The root Avalonia control to host.</param>
    public AvaloniaSurface(SurfaceId id, string name, int width, int height, Control content)
        : base(id, name, width, height)
    {
        ArgumentNullException.ThrowIfNull(content);

        AvaloniaHeadlessRuntime.EnsureInitialized();

        _window = new Window
        {
            Width = width,
            Height = height,
            Background = Brushes.Transparent,
            Content = content
        };

        _window.Show();
        _window.Measure(new Size(width, height));
        _window.Arrange(new Rect(0, 0, width, height));
        _window.UpdateLayout();
    }

    /// <summary>Gets the underlying headless Avalonia <see cref="Window"/>.</summary>
    public Window Window => _window;

    /// <summary>Gets or sets the root Avalonia <see cref="Control"/> hosted by this surface.</summary>
    public Control? Content
    {
        get => _window.Content as Control;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _window.Content = value;
            _window.UpdateLayout();
        }
    }

    /// <summary>
    /// Flushes Avalonia layout and dispatcher jobs, rasterizes the visual tree via Skia into the RGBA8 pixel buffer, and marks the surface dirty.
    /// </summary>
    public void RenderFrame()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Dispatcher.UIThread.RunJobs();

        if (_window.Width != Width || _window.Height != Height)
        {
            _window.Width = Width;
            _window.Height = Height;
        }

        _window.Measure(new Size(Width, Height));
        _window.Arrange(new Rect(0, 0, Width, Height));
        _window.UpdateLayout();

        EnsureRenderTarget();
        RenderTargetBitmap rtb = _renderTarget!;
        rtb.Render(_window);

        CopyRenderTargetToPixels(rtb);
        MarkDirty();
    }

    /// <inheritdoc />
    protected override void OnFocusChanged(bool hasFocus)
    {
        if (_disposed)
        {
            return;
        }

        if (hasFocus)
        {
            _window.Activate();
            _window.Focus();
        }
        else
        {
            _window.FocusManager?.ClearFocus();
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <inheritdoc />
    protected override void OnPointerEvent(in SurfacePointerEvent pointerEvent)
    {
        if (_disposed)
        {
            return;
        }

        Point point = new(pointerEvent.LocalX, pointerEvent.LocalY);
        AvaloniaMouseButton button = MapMouseButton(pointerEvent.Button);

        switch (pointerEvent.Kind)
        {
            case SurfacePointerEventKind.Move:
                _window.MouseMove(point);
                break;

            case SurfacePointerEventKind.Down:
                _window.MouseDown(point, button);
                break;

            case SurfacePointerEventKind.Up:
                _window.MouseUp(point, button);
                break;

            case SurfacePointerEventKind.Scroll:
                _window.MouseWheel(point, new Vector(0, pointerEvent.ScrollDelta));
                break;
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Closes the headless Avalonia window and disposes the offscreen Skia render target.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _renderTarget?.Dispose();
        _renderTarget = null;
        _window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private void EnsureRenderTarget()
    {
        if (_renderTarget is not null && _renderTargetWidth == Width && _renderTargetHeight == Height)
        {
            return;
        }

        _renderTarget?.Dispose();
        _renderTarget = new RenderTargetBitmap(new PixelSize(Width, Height), new Vector(96, 96));
        _renderTargetWidth = Width;
        _renderTargetHeight = Height;
    }

    private unsafe void CopyRenderTargetToPixels(RenderTargetBitmap rtb)
    {
        Span<byte> destination = WriteRgba8Pixels();
        int stride = Width * 4;

        fixed (byte* ptr = destination)
        {
            rtb.CopyPixels(new PixelRect(0, 0, Width, Height), (nint)ptr, destination.Length, stride);
        }

        if (rtb.Format == PixelFormats.Bgra8888)
        {
            for (int i = 0; i < destination.Length; i += 4)
            {
                (destination[i], destination[i + 2]) = (destination[i + 2], destination[i]);
            }
        }
    }

    private static AvaloniaMouseButton MapMouseButton(AibouMouseButton button) => button switch
    {
        AibouMouseButton.Right => AvaloniaMouseButton.Right,
        AibouMouseButton.Middle => AvaloniaMouseButton.Middle,
        _ => AvaloniaMouseButton.Left
    };
}
