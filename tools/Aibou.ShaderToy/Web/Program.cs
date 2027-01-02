using Aibou.Avalonia.Rhi;
using Aibou.RHI.WebGpu;
using Aibou.ShaderToy;
using Avalonia.Browser;

var compiler = new PrecompiledWgslShaderCompiler();
WebGpuRHIDevice CreateDevice() => new(new WebGpuRHIOptions
{
    Bridge = new BrowserWebGpuBridge(),
    ShaderCompiler = compiler
});
using var app = new ToyApp(CreateDevice, compiler)
{
    Translation = new BrowserCompiler(),
    VerifyLive = BrowserCompiler.Verify(),
    StartQuarantined = BrowserCompiler.Quarantined(),
    Launch = LaunchOptions.Parse(BrowserCompiler.Options()),
    ValidatePipelines = BrowserCompiler.Validate,
    RestoreSource = BrowserCompiler.Restore,
    StoreSource = BrowserCompiler.Store,
    CaptureBrowser = BrowserCompiler.Capture,
    ReadBrowserPixel = BrowserCompiler.ReadRed,
    FullscreenBrowser = BrowserCompiler.Fullscreen
};
await app.Build().UseBrowserWindowing(typeof(BrowserAppBuilder).Assembly)
    .StartBrowserAppAsync("input", new BrowserPlatformOptions
    {
        RenderingMode = [BrowserRenderingMode.Software2D],
        RegisterAvaloniaServiceWorker = false
    });
// Browser startup returns once the view is attached. Keep the GPU owners alive for the page lifetime.
await Task.Delay(Timeout.InfiniteTimeSpan);
