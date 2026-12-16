namespace Aibou.Platform.Web;

/// <summary>
/// Represents an HTML canvas presentation surface for browser WebAssembly and VS Code Webview Custom Editor hosts.
/// </summary>
public sealed class WebCanvasWindow : IWindow
{
    private readonly WebInputState _input;
    private bool _resizePending;
    private uint _pendingWidth;
    private uint _pendingHeight;
    private CursorMode _cursorMode = CursorMode.Normal;

    /// <summary>Gets the canvas element ID.</summary>
    public string CanvasElementId { get; }
    /// <summary>Gets the native handle.</summary>
    public nint NativeHandle => nint.Zero;
    /// <summary>Gets or sets the width.</summary>
    public uint Width { get; private set; }
    /// <summary>Gets or sets the height.</summary>
    public uint Height { get; private set; }
    /// <summary>Gets or sets the DPI scale.</summary>
    public float DpiScale { get; private set; } = 1.0f;
    /// <summary>Gets or sets the is closing.</summary>
    public bool IsClosing { get; private set; }
    /// <summary>Gets or sets the is cursor captured.</summary>
    public bool IsCursorCaptured { get; private set; }
    /// <summary>Gets or sets the has focus.</summary>
    public bool HasFocus { get; private set; } = true;

    /// <summary>The cursor mode.</summary>
    public CursorMode CursorMode
    {
        get => _cursorMode;
        set
        {
            if (_cursorMode == value)
            {
                return;
            }

            _cursorMode = value;
            if (OperatingSystem.IsBrowser() && WebPlatformInterop.IsActive(this))
            {
                WebPlatformInterop.SetCursorMode(CanvasElementId, (int)value);
            }
            if (value != CursorMode.Captured && IsCursorCaptured)
            {
                NotifyPointerLockChanged(false);
            }
        }
    }

    /// <summary>Initializes a new instance of <see cref="WebCanvasWindow"/>.</summary>
    public WebCanvasWindow(WindowOptions options, WebInputState input, string canvasElementId = "aibou-canvas")
    {
        _input = input;
        CanvasElementId = canvasElementId;
        Width = options.Width;
        Height = options.Height;
    }

    /// <summary>Updates the canvas dimensions after a browser resize notification.</summary>
    public void NotifyDomResize(uint width, uint height, float devicePixelRatio = 1.0f)
    {
        if (devicePixelRatio > 0f)
        {
            DpiScale = devicePixelRatio;
        }

        if (width > 0 && height > 0 && (width != Width || height != Height))
        {
            _pendingWidth = width;
            _pendingHeight = height;
            _resizePending = true;
        }
    }

    /// <summary>Updates pointer-lock state after a browser notification.</summary>
    public void NotifyPointerLockChanged(bool isLocked)
    {
        IsCursorCaptured = isLocked;
        _input.SetCursorCaptured(isLocked);
    }

    /// <summary>Updates window focus state and clears transient input when focus is lost.</summary>
    public void NotifyFocusChanged(bool hasFocus)
    {
        HasFocus = hasFocus;
        if (!hasFocus)
        {
            IsCursorCaptured = false;
            _input.SetCursorCaptured(false);
            _input.ClearInputState();
        }
    }

    /// <summary>Requests that the host close this window.</summary>
    public void RequestClose() => IsClosing = true;

    /// <summary>Processes pending window-system events and updates input state.</summary>
    public bool PumpEvents()
    {
        _input.AdvanceFrame();
        return !IsClosing;
    }

    /// <summary>Attempts to consume resize.</summary>
    public bool TryConsumeResize(out uint width, out uint height)
    {
        if (_resizePending)
        {
            _resizePending = false;
            Width = _pendingWidth;
            Height = _pendingHeight;
            width = Width;
            height = Height;
            return true;
        }
        width = Width;
        height = Height;
        return false;
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        IsClosing = true;
        if (OperatingSystem.IsBrowser())
        {
            WebPlatformInterop.Release(this);
        }
    }
}
