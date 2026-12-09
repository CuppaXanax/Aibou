using Aibou.Core.Hosting;

namespace Aibou.Platform.Windows;

/// <summary>
/// Manages the Win32 presentation window and input polling as an engine subsystem executing at the start of each frame.
/// </summary>
public sealed class WindowsPlatformSubsystem : IPlatformSubsystem
{
    private readonly Win32Window _window;
    private readonly WindowsInputState _input;

    public string Name => "Aibou.Platform.Windows";
    public int ExecutionOrder => -100; // Runs first each frame

    public IWindow Window => _window;
    public IInputState Input => _input;

    public WindowsPlatformSubsystem(WindowOptions options)
    {
        _input = new WindowsInputState();
        _window = new Win32Window(options, _input);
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
