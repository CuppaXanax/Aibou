using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.ShaderToy;
using Avalonia;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

bool vulkan = args.Where(static arg => arg != "--verify-editor").ToArray() switch
{
    [] or ["--d3d12"] => false,
    ["--vulkan"] => true,
    _ => throw new ArgumentException("Expected [--d3d12 | --vulkan] [--verify-editor].")
};
string cache = Path.Combine(AppContext.BaseDirectory, "shaders");
IShaderCompiler compiler = vulkan
    ? new SpirvDxcShaderCompiler(cacheDirectory: cache)
    : new DxcShaderCompiler(cacheDirectory: cache);
using IRHIDevice device = vulkan
    ? new VulkanRHIDevice(new VulkanRHIOptions { ShaderCompiler = compiler })
    : new D3D12RHIDevice(new D3D12RHIOptions { ShaderCompiler = compiler });
using var app = new ToyApp(device, compiler) { VerifyEditor = args.Contains("--verify-editor") };
return app.Build().UseWin32().With(new Win32PlatformOptions
{
    RenderingMode = [Win32RenderingMode.Software],
    OverlayPopups = true,
    ShouldRenderOnUIThread = true
}).StartWithClassicDesktopLifetime(args);
