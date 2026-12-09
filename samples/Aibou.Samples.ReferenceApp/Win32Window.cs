using System.Runtime.InteropServices;

namespace Aibou.Samples.ReferenceApp;

/// <summary>
/// Minimal Win32 window host for interactive Direct3D 12 swapchain presentation.
/// Supports left-mouse drag camera orbit, mouse wheel zoom, and ESC/close to exit.
/// </summary>
internal sealed class Win32Window : IDisposable
{
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint PM_REMOVE = 0x0001;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_QUIT = 0x0012;
    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_MOUSEMOVE = 0x0200;
    private const uint WM_MOUSEWHEEL = 0x020A;
    private const int VK_ESCAPE = 0x1B;
    private const int SW_SHOW = 5;

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nuint wParam, nint lParam);
    private readonly WndProcDelegate _wndProc;

    public nint Hwnd { get; private set; }
    public uint Width { get; }
    public uint Height { get; }
    public bool IsClosing { get; private set; }

    public float YawRadians { get; private set; } = 0.25f;
    public float PitchRadians { get; private set; } = 0.08f;
    public float ZoomDistance { get; set; } = 2.4f;
    public bool UserInteracted { get; private set; }

    private bool _dragging;
    private int _lastX;
    private int _lastY;

    public Win32Window(string title, uint width, uint height)
    {
        Width = width;
        Height = height;
        _wndProc = WndProc;

        nint hInstance = GetModuleHandleW(null);
        string className = "AibouD3D12WindowClass";

        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            style = 0x0020, // CS_OWNDC
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
            lpszClassName = className
        };
        RegisterClassExW(ref wc);

        var rect = new RECT { Left = 0, Top = 0, Right = (int)width, Bottom = (int)height };
        AdjustWindowRect(ref rect, WS_OVERLAPPEDWINDOW, false);

        Hwnd = CreateWindowExW(
            0,
            className,
            title,
            WS_OVERLAPPEDWINDOW | WS_VISIBLE,
            100, 80,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top,
            nint.Zero,
            nint.Zero,
            hInstance,
            nint.Zero);

        if (Hwnd == nint.Zero)
            throw new InvalidOperationException("Failed to create Win32 window.");

        ShowWindow(Hwnd, SW_SHOW);
    }

    public bool PumpEvents()
    {
        while (PeekMessageW(out MSG msg, nint.Zero, 0, 0, PM_REMOVE))
        {
            if (msg.message == WM_QUIT)
            {
                IsClosing = true;
                return false;
            }
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
        return !IsClosing;
    }

    private nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_DESTROY:
                IsClosing = true;
                PostQuitMessage(0);
                return 0;
            case WM_KEYDOWN:
                if ((int)wParam == VK_ESCAPE)
                {
                    IsClosing = true;
                    PostQuitMessage(0);
                }
                return 0;
            case WM_LBUTTONDOWN:
                _dragging = true;
                UserInteracted = true;
                _lastX = (short)(lParam & 0xFFFF);
                _lastY = (short)((lParam >> 16) & 0xFFFF);
                return 0;
            case WM_LBUTTONUP:
                _dragging = false;
                return 0;
            case WM_MOUSEMOVE:
                if (_dragging)
                {
                    int x = (short)(lParam & 0xFFFF);
                    int y = (short)((lParam >> 16) & 0xFFFF);
                    YawRadians -= (x - _lastX) * 0.008f;
                    PitchRadians = System.Math.Clamp(PitchRadians + (y - _lastY) * 0.006f, -1.2f, 1.2f);
                    _lastX = x;
                    _lastY = y;
                }
                return 0;
            case WM_MOUSEWHEEL:
                short delta = (short)((wParam >> 16) & 0xFFFF);
                ZoomDistance = System.Math.Clamp(ZoomDistance - delta * 0.0015f, 0.7f, 8.0f);
                return 0;
            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    public void Dispose()
    {
        if (Hwnd != nint.Zero)
        {
            DestroyWindow(Hwnd);
            Hwnd = nint.Zero;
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
}
