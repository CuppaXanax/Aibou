using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.ShaderToy;
using Avalonia;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

bool vulkan = args.Where(static arg => arg is not ("--verify-editor" or "--verify-live" or "--verify-recovery" or "--gallery" or "--small") &&
    !arg.StartsWith("--capture=", StringComparison.Ordinal) && !arg.StartsWith("--time=", StringComparison.Ordinal) &&
    !arg.StartsWith("--theme=", StringComparison.Ordinal) && !arg.StartsWith("--frames=", StringComparison.Ordinal) && !arg.StartsWith("--showcase=", StringComparison.Ordinal)).ToArray() switch
{
    [] or ["--d3d12"] => false,
    ["--vulkan"] => true,
    _ => throw new ArgumentException("Expected [--d3d12 | --vulkan] [--verify-editor] [--verify-live].")
};
string cache = Path.Combine(AppContext.BaseDirectory, "shaders");
IShaderCompiler compiler = vulkan
    ? new SpirvDxcShaderCompiler(cacheDirectory: cache)
    : new DxcShaderCompiler(cacheDirectory: cache);
IRHIDevice CreateDevice() => vulkan
    ? new VulkanRHIDevice(new VulkanRHIOptions { ShaderCompiler = compiler })
    : new D3D12RHIDevice(new D3D12RHIOptions { ShaderCompiler = compiler });
using var app = new ToyApp(CreateDevice, compiler)
{
    Launch = LaunchOptions.Parse(args),
    Complete = DesktopCompletion.Complete,
    SwitchBackend = () =>
    {
        var start = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!);
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            start.ArgumentList.Add(typeof(Program).Assembly.Location);
        }
        start.ArgumentList.Add(vulkan ? "--d3d12" : "--vulkan");
        System.Diagnostics.Process.Start(start)?.Dispose();
    },
    VerifyEditor = args.Contains("--verify-editor"),
    VerifyLive = args.Contains("--verify-live"),
    VerifyRecovery = args.Contains("--verify-recovery"),
    CapturePath = args.SingleOrDefault(static arg => arg.StartsWith("--capture=", StringComparison.Ordinal))?[10..]
};
return app.Build().UseWin32().With(new Win32PlatformOptions
{
    RenderingMode = [Win32RenderingMode.Software],
    OverlayPopups = true,
    ShouldRenderOnUIThread = true
}).StartWithClassicDesktopLifetime(args);
