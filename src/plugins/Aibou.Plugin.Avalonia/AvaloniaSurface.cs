using Aibou.Platform;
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
/// Hosts an Avalonia <see cref="Control"/> inside a headless <see cref="Window"/> and rasterizes it on demand
/// (invalidation-driven with minimal changed-pixel dirty-rectangle tracking) into a premultiplied RGBA8 <see cref="PixelSurface"/>.
/// </summary>
public sealed class AvaloniaSurface : PixelSurface, IDisposable
{
    private readonly Window _window;
    private RenderTargetBitmap? _renderTarget;
    private byte[]? _scratchPixels;
    private int _renderTargetWidth;
    private int _renderTargetHeight;
    private bool _needsRender = true;
    private bool _hasRenderedOnce;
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
        : base(id, name, width, height, SurfaceAlphaMode.Premultiplied)
    {
        ArgumentNullException.ThrowIfNull(content);

        AvaloniaHeadlessRuntime.EnsureInitialized();
        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(AvaloniaSurface));

        _window = new Window
        {
            Width = width,
            Height = height,
            Background = Brushes.Transparent,
            Content = content
        };

        _window.LayoutUpdated += OnWindowLayoutUpdated;
        _window.Show();
        _window.Measure(new Size(width, height));
        _window.Arrange(new Rect(0, 0, width, height));
        _window.UpdateLayout();
        _needsRender = true;
    }

    /// <summary>Gets the underlying headless Avalonia <see cref="Window"/>.</summary>
    public Window Window => _window;

    /// <summary>Gets a value indicating whether this surface has pending visual or layout changes requiring rasterization.</summary>
    public bool NeedsRender => _needsRender;

    /// <summary>Gets the total number of frames actually rasterized via Skia.</summary>
    public long RenderedFramesCount { get; private set; }

    /// <summary>Gets the total number of <see cref="RenderFrame()"/> calls skipped because no invalidation occurred.</summary>
    public long SkippedFramesCount { get; private set; }

    /// <summary>Gets or sets the root Avalonia <see cref="Control"/> hosted by this surface.</summary>
    public Control? Content
    {
        get => _window.Content as Control;
        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            AvaloniaHeadlessRuntime.VerifyUiThread(nameof(Content));
            _window.Content = value;
            _window.UpdateLayout();
            _needsRender = true;
        }
    }

    /// <summary>Marks this surface as requiring rasterization on the next <see cref="RenderFrame()"/> call.</summary>
    public void Invalidate() => _needsRender = true;

    /// <summary>
    /// Flushes Avalonia dispatcher jobs and, only if visual or layout invalidation occurred (or size changed),
    /// rasterizes the visual tree via Skia and records only the minimal changed pixel bounding rectangle.
    /// </summary>
    public void RenderFrame() => RenderFrame(force: false);

    /// <summary>
    /// Flushes Avalonia dispatcher jobs and rasterizes the visual tree when invalidated or when <paramref name="force"/> is <see langword="true"/>.
    /// </summary>
    /// <param name="force">When <see langword="true"/>, rasterizes even if no invalidation was recorded.</param>
    /// <returns><see langword="true"/> if Skia rasterization ran; <see langword="false"/> if skipped because the surface was clean.</returns>
    public bool RenderFrame(bool force)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(RenderFrame));

        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

        bool resized = _window.Width != Width || _window.Height != Height;
        if (!force && !_needsRender && !resized)
        {
            SkippedFramesCount++;
            return false;
        }

        if (resized)
        {
            _window.Width = Width;
            _window.Height = Height;
            _hasRenderedOnce = false;
        }

        _window.Measure(new Size(Width, Height));
        _window.Arrange(new Rect(0, 0, Width, Height));
        _window.UpdateLayout();

        EnsureRenderTarget();
        RenderTargetBitmap rtb = _renderTarget!;
        rtb.Render(_window);

        SurfaceDirtyRect changed = CopyAndDiffRenderTargetToPixels(rtb);
        _needsRender = false;
        _hasRenderedOnce = true;
        RenderedFramesCount++;

        if (!changed.IsEmpty)
        {
            MarkDirty(changed);
        }

        return true;
    }

    /// <inheritdoc />
    protected override void OnFocusChanged(bool hasFocus)
    {
        if (_disposed)
        {
            return;
        }

        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(OnFocusChanged));

        if (hasFocus)
        {
            _window.Activate();
            _window.Focus();
        }
        else
        {
            _window.FocusManager?.ClearFocus();
        }

        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        _needsRender = true;
    }

    /// <inheritdoc />
    protected override void OnPointerEvent(in SurfacePointerEvent pointerEvent)
    {
        if (_disposed)
        {
            return;
        }

        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(OnPointerEvent));

        Point point = new(pointerEvent.LocalX, pointerEvent.LocalY);
        AvaloniaMouseButton button = MapMouseButton(pointerEvent.Button);

        switch (pointerEvent.Kind)
        {
            case SurfacePointerEventKind.Move:
            case SurfacePointerEventKind.Enter:
                _window.MouseMove(point);
                break;

            case SurfacePointerEventKind.Leave:
                _window.MouseMove(new Point(-1, -1));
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

        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        _needsRender = true;
    }

    /// <inheritdoc />
    protected override void OnKeyEvent(in SurfaceKeyEvent keyEvent)
    {
        if (_disposed)
        {
            return;
        }

        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(OnKeyEvent));

        Key avaloniaKey = MapKeyCode(keyEvent.Key);
        if (avaloniaKey == Key.None)
        {
            return;
        }

        RawInputModifiers modifiers = MapModifiers(keyEvent.Modifiers);
        if (keyEvent.IsDown)
        {
            _window.KeyPressQwerty(MapPhysicalKey(keyEvent.Key), modifiers);
        }
        else
        {
            _window.KeyReleaseQwerty(MapPhysicalKey(keyEvent.Key), modifiers);
        }

        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        _needsRender = true;
    }

    /// <inheritdoc />
    protected override void OnTextInput(in SurfaceTextInputEvent textEvent)
    {
        if (_disposed || string.IsNullOrEmpty(textEvent.Text))
        {
            return;
        }

        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(OnTextInput));

        _window.KeyTextInput(textEvent.Text);
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
        _needsRender = true;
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

        AvaloniaHeadlessRuntime.VerifyUiThread(nameof(Dispose));

        _disposed = true;
        _window.LayoutUpdated -= OnWindowLayoutUpdated;
        _renderTarget?.Dispose();
        _renderTarget = null;
        _scratchPixels = null;
        _window.Close();
        Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);
    }

    private void OnWindowLayoutUpdated(object? sender, EventArgs e) => _needsRender = true;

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
        _scratchPixels = new byte[checked(Width * Height * 4)];
    }

    private unsafe SurfaceDirtyRect CopyAndDiffRenderTargetToPixels(RenderTargetBitmap rtb)
    {
        Span<byte> destination = WriteRgba8Pixels();
        byte[] scratch = _scratchPixels!;
        int width = Width;
        int height = Height;
        int stride = width * 4;

        // Skia's RenderTargetBitmap produces premultiplied BGRA8888; preserve premultiplied alpha when swizzling to RGBA8888.
        fixed (byte* ptr = scratch)
        {
            rtb.CopyPixels(new PixelRect(0, 0, width, height), (nint)ptr, scratch.Length, stride);
        }

        bool isBgra = rtb.Format == PixelFormats.Bgra8888;
        if (!_hasRenderedOnce)
        {
            if (isBgra)
            {
                for (int i = 0; i < destination.Length; i += 4)
                {
                    destination[i] = scratch[i + 2];
                    destination[i + 1] = scratch[i + 1];
                    destination[i + 2] = scratch[i];
                    destination[i + 3] = scratch[i + 3];
                }
            }
            else
            {
                scratch.AsSpan().CopyTo(destination);
            }

            return new SurfaceDirtyRect(0, 0, width, height);
        }

        int minX = width;
        int minY = height;
        int maxX = -1;
        int maxY = -1;

        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * stride;
            for (int x = 0; x < width; x++)
            {
                int i = rowOffset + (x * 4);
                byte r = isBgra ? scratch[i + 2] : scratch[i];
                byte g = scratch[i + 1];
                byte b = isBgra ? scratch[i] : scratch[i + 2];
                byte a = scratch[i + 3];

                if (destination[i] != r || destination[i + 1] != g || destination[i + 2] != b || destination[i + 3] != a)
                {
                    destination[i] = r;
                    destination[i + 1] = g;
                    destination[i + 2] = b;
                    destination[i + 3] = a;

                    if (x < minX)
                    {
                        minX = x;
                    }

                    if (y < minY)
                    {
                        minY = y;
                    }

                    if (x > maxX)
                    {
                        maxX = x;
                    }

                    if (y > maxY)
                    {
                        maxY = y;
                    }
                }
            }
        }

        return maxX >= minX && maxY >= minY
            ? new SurfaceDirtyRect(minX, minY, maxX - minX + 1, maxY - minY + 1)
            : SurfaceDirtyRect.Empty;
    }

    private static AvaloniaMouseButton MapMouseButton(AibouMouseButton button) => button switch
    {
        AibouMouseButton.Right => AvaloniaMouseButton.Right,
        AibouMouseButton.Middle => AvaloniaMouseButton.Middle,
        _ => AvaloniaMouseButton.Left
    };

    private static RawInputModifiers MapModifiers(SurfaceKeyModifiers modifiers)
    {
        RawInputModifiers result = RawInputModifiers.None;
        if ((modifiers & SurfaceKeyModifiers.Shift) != 0)
        {
            result |= RawInputModifiers.Shift;
        }

        if ((modifiers & SurfaceKeyModifiers.Control) != 0)
        {
            result |= RawInputModifiers.Control;
        }

        if ((modifiers & SurfaceKeyModifiers.Alt) != 0)
        {
            result |= RawInputModifiers.Alt;
        }

        if ((modifiers & SurfaceKeyModifiers.Meta) != 0)
        {
            result |= RawInputModifiers.Meta;
        }

        return result;
    }

    private static Key MapKeyCode(KeyCode key) => key switch
    {
        KeyCode.Backspace => Key.Back,
        KeyCode.Tab => Key.Tab,
        KeyCode.Enter => Key.Enter,
        KeyCode.Shift => Key.LeftShift,
        KeyCode.Control => Key.LeftCtrl,
        KeyCode.Alt => Key.LeftAlt,
        KeyCode.Escape => Key.Escape,
        KeyCode.Space => Key.Space,
        KeyCode.Left => Key.Left,
        KeyCode.Up => Key.Up,
        KeyCode.Right => Key.Right,
        KeyCode.Down => Key.Down,
        >= KeyCode.D0 and <= KeyCode.D9 => Key.D0 + ((int)key - (int)KeyCode.D0),
        >= KeyCode.A and <= KeyCode.Z => Key.A + ((int)key - (int)KeyCode.A),
        >= KeyCode.F1 and <= KeyCode.F12 => Key.F1 + ((int)key - (int)KeyCode.F1),
        _ => Key.None
    };

    private static PhysicalKey MapPhysicalKey(KeyCode key) => key switch
    {
        KeyCode.Backspace => PhysicalKey.Backspace,
        KeyCode.Tab => PhysicalKey.Tab,
        KeyCode.Enter => PhysicalKey.Enter,
        KeyCode.Shift => PhysicalKey.ShiftLeft,
        KeyCode.Control => PhysicalKey.ControlLeft,
        KeyCode.Alt => PhysicalKey.AltLeft,
        KeyCode.Escape => PhysicalKey.Escape,
        KeyCode.Space => PhysicalKey.Space,
        KeyCode.Left => PhysicalKey.ArrowLeft,
        KeyCode.Up => PhysicalKey.ArrowUp,
        KeyCode.Right => PhysicalKey.ArrowRight,
        KeyCode.Down => PhysicalKey.ArrowDown,
        >= KeyCode.D0 and <= KeyCode.D9 => PhysicalKey.Digit0 + ((int)key - (int)KeyCode.D0),
        >= KeyCode.A and <= KeyCode.Z => PhysicalKey.A + ((int)key - (int)KeyCode.A),
        >= KeyCode.F1 and <= KeyCode.F12 => PhysicalKey.F1 + ((int)key - (int)KeyCode.F1),
        _ => PhysicalKey.None
    };
}
