using Aibou.Core.Hosting;

namespace Aibou.Platform.Windows;

/// <summary>
/// Manages the Win32 presentation window and input polling as an engine subsystem executing at the start of each frame.
/// </summary>
public sealed class WindowsPlatformSubsystem : IPlatformSubsystem
{
    private readonly Win32Window _window;
    private readonly WindowsInputState _input;

    /// <inheritdoc />
    public string Name => "Aibou.Platform.Windows";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -100; // Runs first each frame

    /// <inheritdoc />
    public IWindow Window => _window;
    /// <inheritdoc />
    public IInputState Input => _input;

    /// <summary>Initializes a new instance of <see cref="WindowsPlatformSubsystem"/>.</summary>
    public WindowsPlatformSubsystem(WindowOptions options)
    {
        _input = new WindowsInputState();
        _window = new Win32Window(options, _input);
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
