using Aibou.Core.Hosting;

namespace Aibou.Platform.Web;

/// <summary>
/// Implements <see cref="IPlatformSubsystem"/> for WebAssembly / browser and VS Code Webview hosts.
/// </summary>
public sealed class WebPlatformSubsystem : IPlatformSubsystem
{
    private readonly WebCanvasWindow _window;
    private readonly WebInputState _input;
    private readonly WebAccessibilitySettings _accessibilitySettings;
    private readonly IPlatformAccessibilityTransport _accessibilityTransport;
    private readonly IClipboard _clipboard;
    private readonly WebNavigationService _navigation;

    /// <inheritdoc />
    public string Name => "Aibou.Platform.Web";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -100;

    /// <inheritdoc />
    public IWindow Window => _window;
    /// <inheritdoc />
    public IInputState Input => _input;
    /// <inheritdoc />
    public IAccessibilitySettings AccessibilitySettings => _accessibilitySettings;
    /// <summary>Gets the browser-backed retained accessibility transport.</summary>
    public IPlatformAccessibilityTransport AccessibilityTransport => _accessibilityTransport;
    /// <inheritdoc />
    public IClipboard Clipboard => _clipboard;
    /// <summary>Gets the browser navigation service.</summary>
    public WebNavigationService Navigation => _navigation;
    /// <summary>Gets the canvas window.</summary>
    public WebCanvasWindow CanvasWindow => _window;
    /// <summary>Gets the dom input.</summary>
    public WebInputState DomInput => _input;

    /// <summary>Initializes browser event and accessibility preference tracking for this subsystem.</summary>
    public Task InitializeBrowserAsync(string moduleUrl = "../_content/Aibou.Platform.Web/aibou-platform.js")
    {
        if (!OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("Browser initialization is available only in WebAssembly browser hosts.");
        }

        WebPlatformInterop.RegisterNavigationService(_navigation);
        return WebPlatformInterop.InitializeAsync(_window.CanvasElementId, _window, _input, _accessibilitySettings, moduleUrl);
    }

    /// <summary>Initializes a new instance of <see cref="WebPlatformSubsystem"/>.</summary>
    public WebPlatformSubsystem(WindowOptions options, string canvasElementId = "aibou-canvas")
    {
        _input = new WebInputState();
        _accessibilitySettings = new WebAccessibilitySettings();
        _clipboard = new WebClipboard();
        _navigation = new WebNavigationService();
        _accessibilityTransport = new WebPlatformAccessibilityTransport(canvasElementId);
        _window = new WebCanvasWindow(options, _input, canvasElementId);
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    public void Initialize(IAibouServiceProvider services) { }

    /// <summary>Advances this subsystem for the current frame.</summary>
    public void Tick(FrameContext context)
    {
        if (!_window.PumpEvents())
        {
            context.ShouldExit = true;
        }
    }

    /// <summary>Releases subsystem resources after the host stops ticking it.</summary>
    public void Shutdown() { }
    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() => _window.Dispose();
}
