using Aibou.Core.Hosting;

namespace Aibou.Platform.Windows;

/// <summary>
/// Manages the Win32 presentation window and input polling as an engine subsystem executing at the start of each frame.
/// </summary>
public sealed class WindowsPlatformSubsystem : IPlatformSubsystem
{
    private readonly IWindow _window;
    private readonly IInputState _input;
    private readonly WindowsAccessibilitySettings _accessibilitySettings;
    private readonly IClipboard _clipboard;
    private readonly WindowsAccessibilityTransport _accessibilityTransport;

    /// <inheritdoc />
    public string Name => "Aibou.Platform.Windows";
    /// <summary>Gets the execution order.</summary>
    public int ExecutionOrder => -100; // Runs first each frame

    /// <inheritdoc />
    public IWindow Window => _window;
    /// <inheritdoc />
    public IInputState Input => _input;
    /// <inheritdoc />
    public IAccessibilitySettings AccessibilitySettings => _accessibilitySettings;
    /// <summary>Gets the native accessibility transport for UI surfaces.</summary>
    public IPlatformAccessibilityTransport AccessibilityTransport => _accessibilityTransport;
    /// <inheritdoc />
    public IClipboard Clipboard => _clipboard;

    /// <summary>Initializes a new instance of <see cref="WindowsPlatformSubsystem"/>.</summary>
    public WindowsPlatformSubsystem(WindowOptions options)
        : this(options, windowless: false)
    {
    }

    internal WindowsPlatformSubsystem(WindowOptions options, bool windowless, IInputState? windowlessInput = null)
    {
        if (windowless)
        {
            _input = windowlessInput ?? new WindowsInputState();
            _window = new WindowlessWindow(options, hasFocus: windowlessInput is not null);
        }
        else
        {
            var input = new WindowsInputState();
            _input = input;
            _window = new Win32Window(options, input);
        }
        _accessibilitySettings = new WindowsAccessibilitySettings(_window);
        _clipboard = new WindowsClipboard(_window.NativeHandle);
        _accessibilityTransport = new WindowsAccessibilityTransport(_window);
        if (_window is Win32Window win32Window)
        {
            win32Window.SystemSettingsChanged += _accessibilitySettings.Refresh;
        }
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
    public void Shutdown() => _accessibilityTransport.Detach();
    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        _accessibilityTransport.Dispose();
        _window.Dispose();
    }

    private sealed class WindowlessWindow(WindowOptions options, bool hasFocus) : IWindow, IDropTargetHost
    {
        public nint NativeHandle => nint.Zero;
        public uint Width => options.Width;
        public uint Height => options.Height;
        public float DpiScale => 1;
        public bool IsClosing => false;
        public CursorMode CursorMode { get; set; }
        public bool IsCursorCaptured => false;
        public bool HasFocus => hasFocus;
        public IDropTarget? DropTarget { get; set; }
        public bool PumpEvents() => true;
        public bool TryConsumeResize(out uint width, out uint height)
        {
            width = 0;
            height = 0;
            return false;
        }
        public void Dispose() { }
    }
}
