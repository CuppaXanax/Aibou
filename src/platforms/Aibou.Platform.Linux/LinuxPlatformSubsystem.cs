using Aibou.Core.Hosting;
using Aibou.Platform;

namespace Aibou.Platform.Linux;

/// <summary>Manages Linux SDL3 window events and input at the beginning of each engine frame.</summary>
public sealed unsafe class LinuxPlatformSubsystem : IPlatformSubsystem
{
    private readonly Sdl3Native? _sdl;
    private readonly bool _initializedVideoSubsystem;
    private readonly LinuxInputState? _nativeInput;
    private readonly IInputState _input;
    private readonly IWindow _window;
    private readonly LinuxAccessibilitySettings _accessibilitySettings;
    private readonly LinuxAccessibilityTransport _accessibilityTransport;
    private readonly IClipboard _clipboard;
    private bool _disposed;

    /// <inheritdoc />
    public string Name => "Aibou.Platform.Linux";

    /// <summary>Gets the lifecycle execution order.</summary>
    public int ExecutionOrder => -100;

    /// <inheritdoc />
    public IWindow Window => _window;

    /// <inheritdoc />
    public IInputState Input => _input;

    /// <inheritdoc />
    public IAccessibilitySettings AccessibilitySettings => _accessibilitySettings;

    /// <summary>Gets the Linux AT-SPI2 accessibility transport.</summary>
    public IPlatformAccessibilityTransport AccessibilityTransport => _accessibilityTransport;

    /// <inheritdoc />
    public IClipboard Clipboard => _clipboard;

    /// <summary>Initializes a platform subsystem using SDL3's configured Linux video-driver selection.</summary>
    public LinuxPlatformSubsystem(WindowOptions options)
        : this(options, windowless: false)
    {
    }

    internal LinuxPlatformSubsystem(WindowOptions options, bool windowless, IInputState? windowlessInput = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (windowless)
        {
            _sdl = null;
            _nativeInput = windowlessInput is null ? new LinuxInputState(null) : null;
            _input = windowlessInput ?? _nativeInput!;
            _window = new WindowlessWindow(options, hasFocus: windowlessInput is not null);
            _accessibilitySettings = new LinuxAccessibilitySettings(_window);
            _accessibilityTransport = new LinuxAccessibilityTransport(
                enabled: false,
                new LinuxAtSpiDbusHost());
            _clipboard = new LinuxClipboard(null);
            return;
        }

        _sdl = Sdl3Native.TryLoad();
        _initializedVideoSubsystem = _sdl is not null && InitializeVideo(_sdl);
        _nativeInput = new LinuxInputState(_sdl);
        _input = _nativeInput;
        try
        {
            _window = new LinuxWindow(options, _nativeInput, _sdl);
            _accessibilitySettings = new LinuxAccessibilitySettings(_window);
            var nativeWindow = (LinuxWindow)_window;
            _accessibilityTransport = new LinuxAccessibilityTransport(
                enabled: OperatingSystem.IsLinux(),
                new LinuxAtSpiDbusHost(),
                nativeWindow.StartTextInput,
                nativeWindow.UpdateTextInputArea,
                nativeWindow.StopTextInput);
            nativeWindow.SetAccessibilityTransport(_accessibilityTransport);
            _clipboard = new LinuxClipboard(_sdl);
        }
        catch
        {
            _nativeInput.Dispose();
            if (_sdl is not null)
            {
                if (_initializedVideoSubsystem)
                {
                    _sdl.QuitSubSystem(Sdl3Native.InitVideo);
                }
                _sdl.Dispose();
            }
            throw;
        }
    }

    internal static bool InitializeVideo(Sdl3Native sdl)
        => sdl.InitSubSystem(Sdl3Native.InitVideo) != 0;

    /// <inheritdoc />
    public void Initialize(IAibouServiceProvider services) { }

    /// <inheritdoc />
    public void Tick(FrameContext context)
    {
        if (!_window.PumpEvents())
        {
            context.ShouldExit = true;
        }
        _accessibilityTransport.Pump();
        _accessibilitySettings.PumpPendingRefresh();
    }

    /// <inheritdoc />
    public void Shutdown() { }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _accessibilityTransport.Dispose();
        _window.Dispose();
        _nativeInput?.Dispose();
        _accessibilitySettings.Dispose();
        if (_sdl is not null)
        {
            if (_initializedVideoSubsystem)
            {
                _sdl.QuitSubSystem(Sdl3Native.InitVideo);
            }
            _sdl.Dispose();
        }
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
