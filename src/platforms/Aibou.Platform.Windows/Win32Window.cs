using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Aibou.Platform.Windows;

/// <summary>
/// Implements a DPI-aware Win32 presentation window with raw mouse input, cursor capture, focus handling, live resize notification, and input message forwarding.
/// </summary>
public sealed class Win32Window : IWindow
{
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_MAXIMIZEBOX = 0x00010000;
    private const uint PM_REMOVE = 0x0001;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_MOVE = 0x0003;
    private const uint WM_SIZE = 0x0005;
    private const uint WM_ACTIVATE = 0x0006;
    private const uint WM_SETFOCUS = 0x0007;
    private const uint WM_KILLFOCUS = 0x0008;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_SETCURSOR = 0x0020;
    private const uint WM_INPUT = 0x00FF;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const uint WM_SYSKEYDOWN = 0x0104;
    private const uint WM_SYSKEYUP = 0x0105;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_MBUTTONDOWN = 0x0207;
    private const uint WM_MBUTTONUP = 0x0208;
    private const uint WM_MOUSEWHEEL = 0x020A;
    private const uint WM_DPICHANGED = 0x02E0;
    private const int SW_SHOW = 5;
    private const uint WA_INACTIVE = 0;
    private const int HTCLIENT = 1;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEMOUSE = 0;
    private const ushort MOUSE_MOVE_ABSOLUTE = 0x0001;
    private const int VK_F4 = 0x73;

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nuint wParam, nint lParam);
    private readonly WndProcDelegate _wndProc;
    private readonly WindowsInputState _input;

    private bool _resizePending;
    private uint _pendingWidth;
    private uint _pendingHeight;
    private CursorMode _cursorMode = CursorMode.Normal;

    internal event Action? SystemSettingsChanged;

    /// <summary>Gets or sets the native handle.</summary>
    public nint NativeHandle { get; private set; }
    /// <summary>Gets or sets the width.</summary>
    public uint Width { get; private set; }
    /// <summary>Gets or sets the height.</summary>
    public uint Height { get; private set; }
    /// <summary>Gets or sets the DPI scale.</summary>
    public float DpiScale { get; private set; } = 1.0f;
    /// <summary>Gets or sets the is closing.</summary>
    public bool IsClosing { get; private set; }
    /// <summary>Gets or sets the is cursor captured.</summary>
    public bool IsCursorCaptured { get; private set; }
    /// <summary>Gets or sets the has focus.</summary>
    public bool HasFocus { get; private set; } = true;

    /// <summary>The cursor mode.</summary>
    public CursorMode CursorMode
    {
        get => _cursorMode;
        set
        {
            if (_cursorMode == value)
            {
                return;
            }

            _cursorMode = value;
            if (_cursorMode == CursorMode.Captured && HasFocus)
            {
                ApplyCapture();
            }
            else
            {
                ReleaseCaptureInternal();
            }
        }
    }

    /// <summary>Initializes a new instance of <see cref="Win32Window"/>.</summary>
    public Win32Window(WindowOptions options, WindowsInputState input)
    {
        _input = input;
        Width = options.Width;
        Height = options.Height;
        _wndProc = WndProc;

        // Enable Per-Monitor V2 DPI awareness when supported
        try
        {
            SetProcessDpiAwarenessContext((nint)(-4));
        }
        catch (EntryPointNotFoundException)
        {
            // Older Windows versions retain their default DPI awareness.
        }

        nint hInstance = GetModuleHandleW(null);
        string className = $"AibouWin32Class_{Environment.ProcessId}_{GetHashCode()}";

        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            style = 0x0020,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
            hCursor = LoadCursorW(nint.Zero, IDC_ARROW),
            lpszClassName = className
        };
        RegisterClassExW(ref wc);

        uint style = WS_OVERLAPPEDWINDOW | WS_VISIBLE;
        if (!options.Resizable)
        {
            style &= ~(WS_THICKFRAME | WS_MAXIMIZEBOX);
        }

        var rect = new RECT { Left = 0, Top = 0, Right = (int)options.Width, Bottom = (int)options.Height };
        AdjustWindowRect(ref rect, style, false);

        NativeHandle = CreateWindowExW(
            0, className, options.Title, style,
            100, 80,
            rect.Right - rect.Left, rect.Bottom - rect.Top,
            nint.Zero, nint.Zero, hInstance, nint.Zero);

        if (NativeHandle == nint.Zero)
        {
            throw new InvalidOperationException("Failed to create Win32 window.");
        }

        uint dpi = GetDpiForWindow(NativeHandle);
        if (dpi > 0)
        {
            DpiScale = dpi / 96.0f;
        }

        RegisterRawMouseInput(NativeHandle);
        ShowWindow(NativeHandle, SW_SHOW);
        HasFocus = GetForegroundWindow() == NativeHandle;
    }

    /// <summary>Processes pending window-system events and updates input state.</summary>
    public bool PumpEvents()
    {
        _input.BeginFrame();
        while (PeekMessageW(out MSG msg, nint.Zero, 0, 0, PM_REMOVE))
        {
            if (msg.message == WM_QUIT)
            {
                IsClosing = true;
                break;
            }
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        _input.EndEventPump(IsCursorCaptured);
        return !IsClosing;
    }

    /// <summary>Attempts to consume resize.</summary>
    public bool TryConsumeResize(out uint width, out uint height)
    {
        if (_resizePending && _pendingWidth > 0 && _pendingHeight > 0)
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

    private void ApplyCapture()
    {
        if (NativeHandle == nint.Zero)
        {
            return;
        }

        ApplyClipCursor();
        IsCursorCaptured = true;
        SetCursor(nint.Zero);
    }

    private void ReleaseCaptureInternal()
    {
        if (IsCursorCaptured)
        {
            ClipCursor(nint.Zero);
            IsCursorCaptured = false;
        }
    }

    private void ApplyClipCursor()
    {
        if (NativeHandle == nint.Zero)
        {
            return;
        }

        if (!GetClientRect(NativeHandle, out RECT clientRect))
        {
            return;
        }

        var topLeft = new POINT { X = clientRect.Left, Y = clientRect.Top };
        var bottomRight = new POINT { X = clientRect.Right, Y = clientRect.Bottom };
        ClientToScreen(NativeHandle, ref topLeft);
        ClientToScreen(NativeHandle, ref bottomRight);
        var screenRect = new RECT { Left = topLeft.X, Top = topLeft.Y, Right = bottomRight.X, Bottom = bottomRight.Y };
        ClipCursor(ref screenRect);
    }

    private static void RegisterRawMouseInput(nint hwnd)
    {
        var device = new RAWINPUTDEVICE
        {
            usUsagePage = 0x01,
            usUsage = 0x02,
            dwFlags = 0,
            hwndTarget = hwnd
        };
        RegisterRawInputDevices(ref device, 1, (uint)Unsafe.SizeOf<RAWINPUTDEVICE>());
    }

    private unsafe void HandleRawInput(nint lParam)
    {
        uint size = (uint)sizeof(RAWINPUT);
        RAWINPUT raw = default;
        uint bytesRead = GetRawInputData(lParam, RID_INPUT, &raw, ref size, (uint)sizeof(RAWINPUTHEADER));
        if (bytesRead == unchecked((uint)-1) || bytesRead == 0)
        {
            return;
        }

        if (raw.header.dwType == RIM_TYPEMOUSE && (raw.mouse.usFlags & MOUSE_MOVE_ABSOLUTE) == 0)
        {
            _input.OnRawMouseDelta(raw.mouse.lLastX, raw.mouse.lLastY);
        }
    }

    private nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_SETTINGCHANGE:
                SystemSettingsChanged?.Invoke();
                return DefWindowProcW(hwnd, msg, wParam, lParam);
            case WM_DESTROY:
                ReleaseCaptureInternal();
                IsClosing = true;
                PostQuitMessage(0);
                return 0;
            case WM_SIZE:
                uint w = (uint)(lParam & 0xFFFF);
                uint h = (uint)((lParam >> 16) & 0xFFFF);
                if (w > 0 && h > 0 && (w != Width || h != Height))
                {
                    _pendingWidth = w;
                    _pendingHeight = h;
                    _resizePending = true;
                }
                if (IsCursorCaptured)
                {
                    ApplyClipCursor();
                }

                return 0;
            case WM_MOVE:
                if (IsCursorCaptured)
                {
                    ApplyClipCursor();
                }

                return 0;
            case WM_ACTIVATE:
                uint activeState = (uint)(wParam & 0xFFFF);
                if (activeState == WA_INACTIVE)
                {
                    HasFocus = false;
                    ReleaseCaptureInternal();
                    _input.ClearInputState();
                }
                else
                {
                    HasFocus = true;
                    if (IsCursorCaptured)
                    {
                        ApplyClipCursor();
                    }
                }
                return DefWindowProcW(hwnd, msg, wParam, lParam);
            case WM_SETFOCUS:
                HasFocus = true;
                if (IsCursorCaptured)
                {
                    ApplyClipCursor();
                }

                return 0;
            case WM_KILLFOCUS:
                HasFocus = false;
                ReleaseCaptureInternal();
                _input.ClearInputState();
                return 0;
            case WM_SETCURSOR:
                if ((short)(lParam & 0xFFFF) == HTCLIENT && (_cursorMode == CursorMode.Hidden || IsCursorCaptured))
                {
                    SetCursor(nint.Zero);
                    return 1;
                }
                return DefWindowProcW(hwnd, msg, wParam, lParam);
            case WM_INPUT:
                HandleRawInput(lParam);
                return DefWindowProcW(hwnd, msg, wParam, lParam);
            case WM_DPICHANGED:
                uint newDpi = (uint)(wParam & 0xFFFF);
                if (newDpi > 0)
                {
                    DpiScale = newDpi / 96.0f;
                }

                return 0;
            case WM_KEYDOWN:
                _input.OnKey((int)(wParam & 0xFF), down: true);
                return 0;
            case WM_KEYUP:
                _input.OnKey((int)(wParam & 0xFF), down: false);
                return 0;
            case WM_SYSKEYDOWN:
                int sysKeyDown = (int)(wParam & 0xFF);
                _input.OnKey(sysKeyDown, down: true);
                return sysKeyDown == VK_F4 ? DefWindowProcW(hwnd, msg, wParam, lParam) : 0;
            case WM_SYSKEYUP:
                int sysKeyUp = (int)(wParam & 0xFF);
                _input.OnKey(sysKeyUp, down: false);
                return sysKeyUp == VK_F4 ? DefWindowProcW(hwnd, msg, wParam, lParam) : 0;
            case WM_LBUTTONDOWN:
                if (_cursorMode == CursorMode.Captured && !IsCursorCaptured && HasFocus)
                {
                    ApplyCapture();
                }

                _input.OnMouseButton(MouseButton.Left, true);
                return 0;
            case WM_LBUTTONUP:
                _input.OnMouseButton(MouseButton.Left, false);
                return 0;
            case WM_RBUTTONDOWN:
                if (_cursorMode == CursorMode.Captured && !IsCursorCaptured && HasFocus)
                {
                    ApplyCapture();
                }

                _input.OnMouseButton(MouseButton.Right, true);
                return 0;
            case WM_RBUTTONUP:
                _input.OnMouseButton(MouseButton.Right, false);
                return 0;
            case WM_MBUTTONDOWN:
                if (_cursorMode == CursorMode.Captured && !IsCursorCaptured && HasFocus)
                {
                    ApplyCapture();
                }

                _input.OnMouseButton(MouseButton.Middle, true);
                return 0;
            case WM_MBUTTONUP:
                _input.OnMouseButton(MouseButton.Middle, false);
                return 0;
            case WM_MOUSEMOVE:
                _input.OnMouseMove((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF));
                return 0;
            case WM_MOUSEWHEEL:
                _input.OnMouseWheel((short)((wParam >> 16) & 0xFFFF));
                return 0;
            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        ReleaseCaptureInternal();
        if (NativeHandle != nint.Zero)
        {
            DestroyWindow(NativeHandle);
            NativeHandle = nint.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public int ptX; public int ptY; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public nint hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public nint hDevice;
        public nuint wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWMOUSE
    {
        public ushort usFlags;
        public ushort usPadding;
        public uint ulButtons;
        public uint ulRawButtons;
        public int lLastX;
        public int lLastY;
        public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUT
    {
        public RAWINPUTHEADER header;
        public RAWMOUSE mouse;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool AdjustWindowRect(ref RECT lpRect, uint dwStyle, bool bMenu);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool PeekMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    private const nint IDC_ARROW = 32512;

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint LoadCursorW(nint hInstance, nint lpCursorName);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint DefWindowProcW(nint hWnd, uint uMsg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDpiForWindow(nint hWnd);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetProcessDpiAwarenessContext(nint value);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern unsafe uint GetRawInputData(nint hRawInput, uint uiCommand, void* pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool ClipCursor(ref RECT lpRect);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool ClipCursor(nint lpRect);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GetClientRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetCursor(nint hCursor);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetForegroundWindow();
}
