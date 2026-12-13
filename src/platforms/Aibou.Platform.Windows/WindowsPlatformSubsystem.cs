using Aibou.Core.Hosting;

namespace Aibou.Platform.Windows;

/// <summary>
/// Manages the Win32 presentation window and input polling as an engine subsystem executing at the start of each frame.
/// </summary>
public sealed class WindowsPlatformSubsystem : IPlatformSubsystem
{
    private readonly Win32Window _window;
    private readonly WindowsInputState _input;

    /// <summary>Gets the name.</summary>
    public string Name => "Aibou.Platform.Windows";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -100; // Runs first each frame

    /// <summary>Gets the window.</summary>
    public IWindow Window => _window;
    /// <summary>Gets the input.</summary>
    public IInputState Input => _input;

    /// <summary>Initializes a new instance of <see cref="WindowsPlatformSubsystem"/>.</summary>
    public WindowsPlatformSubsystem(WindowOptions options)
    {
        _input = new WindowsInputState();
        _window = new Win32Window(options, _input);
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
