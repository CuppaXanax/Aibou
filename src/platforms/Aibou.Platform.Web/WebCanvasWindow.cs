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

    public string CanvasElementId { get; }
    public nint NativeHandle => nint.Zero;
    public uint Width { get; private set; }
    public uint Height { get; private set; }
    public float DpiScale { get; private set; } = 1.0f;
    public bool IsClosing { get; private set; }

    public WebCanvasWindow(WindowOptions options, WebInputState input, string canvasElementId = "aibou-canvas")
    {
        _input = input;
        CanvasElementId = canvasElementId;
        Width = options.Width;
        Height = options.Height;
    }

    public void NotifyDomResize(uint width, uint height, float devicePixelRatio = 1.0f)
    {
        if (devicePixelRatio > 0f) DpiScale = devicePixelRatio;
        if (width > 0 && height > 0 && (width != Width || height != Height))
        {
            _pendingWidth = width;
            _pendingHeight = height;
            _resizePending = true;
        }
    }

    public void RequestClose() => IsClosing = true;

    public bool PumpEvents()
    {
        _input.AdvanceFrame();
        return !IsClosing;
    }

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

    public void Dispose() => IsClosing = true;
}
