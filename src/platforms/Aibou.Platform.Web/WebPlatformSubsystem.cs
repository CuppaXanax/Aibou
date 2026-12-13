using Aibou.Core.Hosting;

namespace Aibou.Platform.Web;

/// <summary>
/// Implements <see cref="IPlatformSubsystem"/> for WebAssembly / browser and VS Code Webview hosts.
/// </summary>
public sealed class WebPlatformSubsystem : IPlatformSubsystem
{
    private readonly WebCanvasWindow _window;
    private readonly WebInputState _input;

    /// <summary>Gets the name.</summary>
    public string Name => "Aibou.Platform.Web";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -100;

    /// <summary>Gets the window.</summary>
    public IWindow Window => _window;
    /// <summary>Gets the input.</summary>
    public IInputState Input => _input;
    /// <summary>Gets the canvas window.</summary>
    public WebCanvasWindow CanvasWindow => _window;
    /// <summary>Gets the dom input.</summary>
    public WebInputState DomInput => _input;

    /// <summary>Initializes a new instance of <see cref="WebPlatformSubsystem"/>.</summary>
    public WebPlatformSubsystem(WindowOptions options, string canvasElementId = "aibou-canvas")
    {
        _input = new WebInputState();
        _window = new WebCanvasWindow(options, _input, canvasElementId);
    }

    /// <summary>Performs the initialize operation.</summary>
    public void Initialize(IAibouServiceProvider services) { }

    /// <summary>Performs the tick operation.</summary>
    public void Tick(FrameContext context)
    {
        if (!_window.PumpEvents())
        {
            context.ShouldExit = true;
        }
    }

    /// <summary>Performs the shutdown operation.</summary>
    public void Shutdown() { }
    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() => _window.Dispose();
}
