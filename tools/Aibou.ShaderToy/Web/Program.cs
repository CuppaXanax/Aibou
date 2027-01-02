using Aibou.Avalonia.Rhi;
using Aibou.RHI.WebGpu;
using Aibou.ShaderToy;
using Avalonia.Browser;

var compiler = new PrecompiledWgslShaderCompiler();
using var device = new WebGpuRHIDevice(new WebGpuRHIOptions
{
    Bridge = new BrowserWebGpuBridge(),
    ShaderCompiler = compiler
});
using var app = new ToyApp(device, compiler);
await app.Build().UseBrowserWindowing(typeof(BrowserAppBuilder).Assembly)
    .StartBrowserAppAsync("input", new BrowserPlatformOptions
    {
        RenderingMode = [BrowserRenderingMode.Software2D],
        RegisterAvaloniaServiceWorker = false
    });
// Browser startup returns once the view is attached. Keep the GPU owners alive for the page lifetime.
await Task.Delay(Timeout.InfiniteTimeSpan);
