using System.Runtime.InteropServices;

namespace Aibou.Platform.Windows;

/// <summary>
/// Implements a DPI-aware Win32 presentation window with live resize notification and input message forwarding.
/// </summary>
public sealed class Win32Window : IWindow
{
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_THICKFRAME = 0x00040000;
    private const uint WS_MAXIMIZEBOX = 0x00010000;
    private const uint PM_REMOVE = 0x0001;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_SIZE = 0x0005;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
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

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nuint wParam, nint lParam);
    private readonly WndProcDelegate _wndProc;
    private readonly WindowsInputState _input;

    private bool _resizePending;
    private uint _pendingWidth;
    private uint _pendingHeight;

    public nint NativeHandle { get; private set; }
    public uint Width { get; private set; }
    public uint Height { get; private set; }
    public float DpiScale { get; private set; } = 1.0f;
    public bool IsClosing { get; private set; }

    public Win32Window(WindowOptions options, WindowsInputState input)
    {
        _input = input;
        Width = options.Width;
        Height = options.Height;
        _wndProc = WndProc;

        // Enable Per-Monitor V2 DPI awareness when supported
        try { SetProcessDpiAwarenessContext((nint)(-4)); } catch { /* ignore if already set */ }

        nint hInstance = GetModuleHandleW(null);
        string className = $"AibouWin32Class_{Environment.ProcessId}_{GetHashCode()}";

        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            style = 0x0020,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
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
            throw new InvalidOperationException("Failed to create Win32 window.");

        uint dpi = GetDpiForWindow(NativeHandle);
        if (dpi > 0) DpiScale = dpi / 96.0f;

        ShowWindow(NativeHandle, SW_SHOW);
    }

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
        _input.EndEventPump();
        return !IsClosing;
    }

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

    private nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_DESTROY:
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
                return 0;
            case WM_DPICHANGED:
                uint newDpi = (uint)(wParam & 0xFFFF);
                if (newDpi > 0) DpiScale = newDpi / 96.0f;
                return 0;
            case WM_KEYDOWN:
                _input.OnKey((int)(wParam & 0xFF), down: true);
                return 0;
            case WM_KEYUP:
                _input.OnKey((int)(wParam & 0xFF), down: false);
                return 0;
            case WM_LBUTTONDOWN: _input.OnMouseButton(MouseButton.Left, true); return 0;
            case WM_LBUTTONUP:   _input.OnMouseButton(MouseButton.Left, false); return 0;
            case WM_RBUTTONDOWN: _input.OnMouseButton(MouseButton.Right, true); return 0;
            case WM_RBUTTONUP:   _input.OnMouseButton(MouseButton.Right, false); return 0;
            case WM_MBUTTONDOWN: _input.OnMouseButton(MouseButton.Middle, true); return 0;
            case WM_MBUTTONUP:   _input.OnMouseButton(MouseButton.Middle, false); return 0;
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

    public void Dispose()
    {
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
    private struct MSG { public nint hwnd; public uint message; public nuint wParam; public nint lParam; public uint time; public int ptX; public int ptY; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool AdjustWindowRect(ref RECT lpRect, uint dwStyle, bool bMenu);

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DispatchMessageW(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint hWnd, uint uMsg, nuint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(nint value);
}
