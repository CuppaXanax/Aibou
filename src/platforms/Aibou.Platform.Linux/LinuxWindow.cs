using System.Text;
using System.Runtime.InteropServices;
using Aibou.Platform;

namespace Aibou.Platform.Linux;

/// <summary>
/// Provides an SDL3-backed Linux window with resize/focus event handling and an opaque native window handle.
/// </summary>
public sealed unsafe class LinuxWindow : IWindow, IDropTargetHost
{
    private const ulong WindowResizable = 0x00000020;
    private const ulong WindowVulkan = 0x10000000;
    private const ulong WindowInputFocus = 0x00000200;
    private const uint EventQuit = 0x100;
    private const uint EventWindowResized = 0x206;
    private const uint EventWindowPixelSizeChanged = 0x207;
    private const uint EventWindowFocusGained = 0x20E;
    private const uint EventWindowFocusLost = 0x20F;
    private const uint EventWindowCloseRequested = 0x210;
    private const uint EventKeyDown = 0x300;
    private const uint EventKeyUp = 0x301;
    private const uint EventMouseMotion = 0x400;
    private const uint EventMouseButtonDown = 0x401;
    private const uint EventMouseButtonUp = 0x402;
    private const uint EventMouseWheel = 0x403;

    private readonly Sdl3Native? _sdl;
    private readonly LinuxInputState _input;
    private readonly bool _ownsNative;
    private readonly bool _ownsInput;
    private readonly bool _initializedVideoSubsystem;
    private readonly uint _windowId;
    private LinuxAccessibilityTransport? _accessibilityTransport;
    private uint _pendingWidth;
    private uint _pendingHeight;
    private bool _resizePending;
    private CursorMode _cursorMode;
    private bool _resizable;
    private bool _disposed;

    /// <inheritdoc />
    public nint NativeHandle { get; private set; }

    /// <inheritdoc />
    public uint Width { get; private set; }

    /// <inheritdoc />
    public uint Height { get; private set; }

    /// <inheritdoc />
    public float DpiScale => 1.0f;

    /// <inheritdoc />
    public bool IsClosing { get; private set; }

    /// <inheritdoc />
    public bool IsCursorCaptured { get; private set; }

    /// <inheritdoc />
    public bool HasFocus { get; private set; }

    /// <inheritdoc />
    public IDropTarget? DropTarget { get; set; }

    internal void SetAccessibilityTransport(LinuxAccessibilityTransport transport)
        => _accessibilityTransport = transport;

    internal bool StartTextInput(AccessibilityRect caretBounds)
    {
        if (_sdl is null || NativeHandle == nint.Zero || _disposed)
        {
            return false;
        }

        if (_sdl.StartTextInput(NativeHandle) == 0)
        {
            return false;
        }
        SetTextInputArea(caretBounds);
        return true;
    }

    internal void UpdateTextInputArea(AccessibilityRect caretBounds) => SetTextInputArea(caretBounds);

    internal void StopTextInput()
    {
        if (_sdl is not null && NativeHandle != nint.Zero && !_disposed)
        {
            _sdl.StopTextInput(NativeHandle);
        }
    }

    /// <summary>Gets or sets whether the window is resizable.</summary>
    public bool Resizable
    {
        get => _resizable;
        set
        {
            _resizable = value;
            if (_sdl is not null && NativeHandle != nint.Zero && !_disposed)
            {
                _sdl.SetWindowResizable(NativeHandle, value ? (byte)1 : (byte)0);
            }
        }
    }

    /// <inheritdoc />
    public CursorMode CursorMode
    {
        get => _cursorMode;
        set
        {
            _cursorMode = value;
            ApplyCursorMode();
        }
    }

    internal LinuxWindow(WindowOptions options, LinuxInputState input, Sdl3Native? sdl)
        : this(options, input, sdl, ownsNative: false, ownsInput: false)
    {
    }

    /// <summary>Initializes a new SDL3 window and its standalone input state when run on Linux.</summary>
    public LinuxWindow(WindowOptions options)
        : this(options, CreateOwnedInput(out Sdl3Native? native, out bool initializedVideo), native, ownsNative: true, ownsInput: true, initializedVideo)
    {
    }

    private LinuxWindow(WindowOptions options, LinuxInputState input, Sdl3Native? sdl, bool ownsNative, bool ownsInput, bool initializedVideo = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
        _sdl = sdl;
        _ownsNative = ownsNative;
        _ownsInput = ownsInput;
        _initializedVideoSubsystem = initializedVideo;
        Width = options.Width;
        Height = options.Height;
        Resizable = options.Resizable;
        if (_sdl is null || !OperatingSystem.IsLinux())
        {
            return;
        }

        ulong flags = options.Resizable ? WindowResizable : 0ul;
        byte[] title = Encoding.UTF8.GetBytes(options.Title + '\0');
        fixed (byte* titlePointer = title)
        {
            NativeHandle = _sdl.CreateWindow(titlePointer, checked((int)options.Width), checked((int)options.Height), flags | WindowVulkan);
            if (NativeHandle == nint.Zero)
            {
                string vulkanError = Marshal.PtrToStringUTF8((nint)_sdl.GetError()) ?? string.Empty;
                if (vulkanError.Contains("Vulkan", StringComparison.OrdinalIgnoreCase))
                {
                    NativeHandle = _sdl.CreateWindow(titlePointer, checked((int)options.Width), checked((int)options.Height), flags);
                }
            }
        }
        if (NativeHandle == nint.Zero)
        {
            string error = Marshal.PtrToStringUTF8((nint)_sdl.GetError()) ?? "Unknown SDL3 error.";
            ReleaseOwnedResources();
            throw new InvalidOperationException($"SDL3 failed to create the Linux window: {error}");
        }
        _windowId = _sdl.GetWindowId(NativeHandle);
        HasFocus = (_sdl.GetWindowFlags(NativeHandle) & WindowInputFocus) != 0;
        ApplyCursorMode();
    }

    /// <inheritdoc />
    public bool PumpEvents()
    {
        _input.BeginFrame();
        if (_sdl is not null && NativeHandle != nint.Zero && !_disposed)
        {
            Sdl3Native.Event nativeEvent = default;
            while (_sdl.PollEvent(&nativeEvent) != 0)
            {
                ProcessEvent(in nativeEvent);
            }
            HasFocus = (_sdl.GetWindowFlags(NativeHandle) & WindowInputFocus) != 0;
        }
        if (!HasFocus)
        {
            ReleaseCursorCapture();
            _input.ClearInputState();
        }
        _input.EndEventPump(IsCursorCaptured);
        return !IsClosing;
    }

    /// <inheritdoc />
    public bool TryConsumeResize(out uint width, out uint height)
    {
        if (_resizePending && _pendingWidth > 0 && _pendingHeight > 0)
        {
            Width = _pendingWidth;
            Height = _pendingHeight;
            _resizePending = false;
            width = Width;
            height = Height;
            return true;
        }
        width = Width;
        height = Height;
        return false;
    }

    /// <summary>Creates a Vulkan presentation surface for this window's SDL instance.</summary>
    public nint CreateVulkanSurface(nint vkInstance)
    {
        if (_sdl is null || _sdl.VulkanCreateSurface == null ||
            NativeHandle == nint.Zero || vkInstance == nint.Zero || _disposed)
        {
            return nint.Zero;
        }

        nint surface = nint.Zero;
        return _sdl.VulkanCreateSurface(NativeHandle, vkInstance, nint.Zero, &surface) != 0 ? surface : nint.Zero;
    }

    /// <summary>Returns the Vulkan instance extensions required to create a presentation surface for this window.</summary>
    public IReadOnlyList<string> GetRequiredVulkanInstanceExtensions()
    {
        if (_sdl is null || _sdl.VulkanGetInstanceExtensions == null || NativeHandle == nint.Zero || _disposed)
        {
            throw new InvalidOperationException("Vulkan instance extensions are unavailable because the SDL3 Vulkan window is not initialized.");
        }

        uint count = 0;
        byte** names = _sdl.VulkanGetInstanceExtensions(&count);
        if (names is null)
        {
            string error = Marshal.PtrToStringUTF8((nint)_sdl.GetError()) ?? "SDL3 returned no Vulkan instance extensions.";
            throw new InvalidOperationException($"SDL3 failed to provide required Vulkan instance extensions: {error}");
        }

        var extensions = new string[checked((int)count)];
        for (int index = 0; index < extensions.Length; index++)
        {
            extensions[index] = Marshal.PtrToStringUTF8((nint)names[index]) ?? string.Empty;
        }
        return Array.AsReadOnly(extensions);
    }

    private static LinuxInputState CreateOwnedInput(out Sdl3Native? sdl, out bool initializedVideo)
    {
        sdl = Sdl3Native.TryLoad();
        initializedVideo = sdl is not null && LinuxPlatformSubsystem.InitializeVideo(sdl);
        return new LinuxInputState(sdl, ownsNative: false);
    }

    private void ProcessEvent(in Sdl3Native.Event nativeEvent)
    {
        if (nativeEvent.Type == EventQuit)
        {
            IsClosing = true;
            return;
        }
        if (nativeEvent.WindowId != _windowId)
        {
            return;
        }

        switch (nativeEvent.Type)
        {
            case 0x303:
                _accessibilityTransport?.OnTextInput(Marshal.PtrToStringUTF8(nativeEvent.Text) ?? string.Empty);
                break;
            case 0x302:
                _accessibilityTransport?.OnTextEditing(
                    Marshal.PtrToStringUTF8(nativeEvent.Text) ?? string.Empty,
                    nativeEvent.TextStart,
                    nativeEvent.TextLength);
                break;
            case EventWindowResized:
            case EventWindowPixelSizeChanged:
                if (nativeEvent.Data1 > 0 && nativeEvent.Data2 > 0)
                {
                    _pendingWidth = (uint)nativeEvent.Data1;
                    _pendingHeight = (uint)nativeEvent.Data2;
                    _resizePending = true;
                }
                break;
            case EventWindowFocusGained:
                HasFocus = true;
                ApplyCursorMode();
                break;
            case EventWindowFocusLost:
                HasFocus = false;
                ReleaseCursorCapture();
                _input.ClearInputState();
                break;
            case EventWindowCloseRequested:
                IsClosing = true;
                break;
            case EventKeyDown:
                _input.OnScancode(nativeEvent.Scancode, down: true);
                break;
            case EventKeyUp:
                _input.OnScancode(nativeEvent.Scancode, down: false);
                break;
            case EventMouseMotion:
                _input.OnMouseMove(nativeEvent.X, nativeEvent.Y, nativeEvent.Xrel, nativeEvent.Yrel);
                break;
            case EventMouseButtonDown:
            case EventMouseButtonUp:
                MouseButton button = nativeEvent.Button switch
                {
                    1 => MouseButton.Left,
                    2 => MouseButton.Middle,
                    3 => MouseButton.Right,
                    _ => (MouseButton)byte.MaxValue
                };
                _input.OnMouseButton(button, nativeEvent.Type == EventMouseButtonDown);
                break;
            case EventMouseWheel:
                float direction = nativeEvent.WheelDirection == 1 ? -1.0f : 1.0f;
                _input.OnMouseWheel(nativeEvent.WheelY * direction);
                break;
        }
    }

    private void SetTextInputArea(AccessibilityRect caretBounds)
    {
        if (_sdl?.SetTextInputArea == null || NativeHandle == nint.Zero || _disposed)
        {
            return;
        }

        var area = new Sdl3Native.Rect
        {
            X = (int)MathF.Floor(caretBounds.X),
            Y = (int)MathF.Floor(caretBounds.Y),
            Width = Math.Max(1, (int)MathF.Ceiling(caretBounds.Width)),
            Height = Math.Max(1, (int)MathF.Ceiling(caretBounds.Height))
        };
        _sdl.SetTextInputArea(NativeHandle, &area, 0);
    }

    private void ApplyCursorMode()
    {
        if (_sdl is null || NativeHandle == nint.Zero || _disposed)
        {
            return;
        }
        bool capture = _cursorMode == CursorMode.Captured && HasFocus;
        if (_sdl.SetWindowRelativeMouseMode(NativeHandle, capture ? (byte)1 : (byte)0) != 0)
        {
            IsCursorCaptured = capture;
        }
        _sdl.SetWindowMouseGrab(NativeHandle, capture ? (byte)1 : (byte)0);
        if (_cursorMode is CursorMode.Hidden or CursorMode.Captured)
        {
            _sdl.HideCursor();
        }
        else
        {
            _sdl.ShowCursor();
        }
    }

    private void ReleaseCursorCapture()
    {
        if (_sdl is null || NativeHandle == nint.Zero)
        {
            IsCursorCaptured = false;
            return;
        }
        _sdl.SetWindowRelativeMouseMode(NativeHandle, 0);
        _sdl.SetWindowMouseGrab(NativeHandle, 0);
        _sdl.ShowCursor();
        IsCursorCaptured = false;
    }

    private void ReleaseOwnedResources()
    {
        if (_ownsInput)
        {
            _input.Dispose();
        }
        if (_ownsNative && _sdl is not null)
        {
            if (_initializedVideoSubsystem)
            {
                _sdl.QuitSubSystem(Sdl3Native.InitVideo);
            }
            _sdl.Dispose();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        ReleaseCursorCapture();
        if (_sdl is not null && NativeHandle != nint.Zero)
        {
            _sdl.DestroyWindow(NativeHandle);
            NativeHandle = nint.Zero;
        }
        ReleaseOwnedResources();
    }
}
