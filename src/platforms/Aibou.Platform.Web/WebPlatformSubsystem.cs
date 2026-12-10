using Aibou.Core.Hosting;

namespace Aibou.Platform.Web;

/// <summary>
/// Implements <see cref="IPlatformSubsystem"/> for WebAssembly / browser and VS Code Webview hosts.
/// </summary>
public sealed class WebPlatformSubsystem : IPlatformSubsystem
{
    private readonly WebCanvasWindow _window;
    private readonly WebInputState _input;

    public string Name => "Aibou.Platform.Web";
    public int ExecutionOrder => -100;

    public IWindow Window => _window;
    public IInputState Input => _input;
    public WebCanvasWindow CanvasWindow => _window;
    public WebInputState DomInput => _input;

    public WebPlatformSubsystem(WindowOptions options, string canvasElementId = "aibou-canvas")
    {
        _input = new WebInputState();
        _window = new WebCanvasWindow(options, _input, canvasElementId);
    }

    public void Initialize(IAibouServiceProvider services) { }

    public void Tick(FrameContext context)
    {
        if (!_window.PumpEvents())
        {
            context.ShouldExit = true;
        }
    }

    public void Shutdown() { }
    public void Dispose() => _window.Dispose();
}
