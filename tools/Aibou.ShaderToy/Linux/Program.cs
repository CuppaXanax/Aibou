using System.Runtime.InteropServices;
using Aibou.RHI.Vulkan;
using Aibou.ShaderToy;
using Avalonia;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]

using var display = new XDisplay();
var compiler = new SpirvDxcShaderCompiler(Environment.GetEnvironmentVariable("AIBOU_DXC_PATH"),
    Path.Combine(AppContext.BaseDirectory, "shaders"));
VulkanRHIDevice CreateDevice() => new(new VulkanRHIOptions
{
    ShaderCompiler = compiler,
    AdditionalInstanceExtensions = ["VK_KHR_xlib_surface"],
    SurfaceFactory = display.CreateSurface
});
using var app = new ToyApp(CreateDevice, compiler)
{
    Launch = LaunchOptions.Parse(args),
    Complete = DesktopCompletion.Complete,
    VerifyEditor = args.Contains("--verify-editor"),
    VerifyLive = args.Contains("--verify-live"),
    VerifyRecovery = args.Contains("--verify-recovery"),
    CapturePath = args.SingleOrDefault(static arg => arg.StartsWith("--capture=", StringComparison.Ordinal))?[10..]
};
app.Attaching += display.SetWindow;
int exitCode = app.Build().UseX11().With(new X11PlatformOptions
{
    RenderingMode = [X11RenderingMode.Software],
    OverlayPopups = true,
    ShouldRenderOnUIThread = true
}).StartWithClassicDesktopLifetime(args);
Console.WriteLine("X11 dispatcher stopped.");
app.Dispose();
display.Dispose();
if (Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") is not null)
{
    // Mesa's WSL D3D12 driver can deadlock in its process-exit destructors, even
    // after Vulkan and both X connections are closed. All owners have shut down.
    Console.Out.Flush();
    Console.Error.Flush();
    XDisplay.ExitAfterShutdown(exitCode);
}
return exitCode;

internal sealed partial class XDisplay : IDisposable
{
    private nint _display = Open();
    private static nint Open()
    {
        _ = XInitThreads();
        return XOpenDisplay(0);
    }
    private nint _window;
    public void SetWindow(nint window) => _window = window;
    public nint CreateSurface(nint instance)
    {
        if (_display == 0 || _window == 0)
        {
            throw new InvalidOperationException("No X11 window for Vulkan.");
        }
        var info = new XlibSurfaceCreateInfo { Type = 1000004000, Display = _display, Window = _window };
        int result = vkCreateXlibSurfaceKHR(instance, in info, 0, out nint surface);
        if (result != 0)
        {
            throw new InvalidOperationException($"vkCreateXlibSurfaceKHR: {result}");
        }
        return surface;
    }
    public void Dispose()
    {
        if (_display != 0)
        {
            _ = XCloseDisplay(_display);
            _display = 0;
            Console.WriteLine("Vulkan X11 connection closed.");
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct XlibSurfaceCreateInfo
    {
        public uint Type;
        public nint Next;
        public uint Flags;
        public nint Display;
        public nint Window;
    }
    [LibraryImport("libX11.so.6")]
    private static partial int XInitThreads();
    [LibraryImport("libc", EntryPoint = "_Exit")]
    internal static partial void ExitAfterShutdown(int status);
    [LibraryImport("libX11.so.6")]
    private static partial nint XOpenDisplay(nint name);
    [LibraryImport("libX11.so.6")]
    private static partial int XCloseDisplay(nint display);
    [LibraryImport("libvulkan.so.1")]
    private static partial int vkCreateXlibSurfaceKHR(nint instance, in XlibSurfaceCreateInfo info, nint allocator, out nint surface);
}
