using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Audio.WebAudio;
using Aibou.Content;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
#if DEBUG && !AIBOU_PACKAGED
using Aibou.Development;
#endif
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.RHI;
using Aibou.RHI.WebGpu;
using Aibou.Platform.Web;

namespace JamStarter;

[SupportedOSPlatform("browser")]
public static partial class Program
{
    private static IAibouHost host = null!;
    private static RendererSubsystem renderer = null!;
    private static GameLoop loop = null!;
    private static readonly Game game = new();
#if AIBOU_PACKAGED
    private static byte[]? shaderArchive;
#endif
    private static WebBundleContentProvider? packages;

    public static void Main() { }

    [JSExport]
    public static Task<bool> IsPackaged()
    {
#if AIBOU_PACKAGED
        return Task.FromResult(true);
#else
        return Task.FromResult(false);
#endif
    }

#if AIBOU_THREAD_SMOKE
    [JSExport]
    public static async Task<string> WorkerThreadProbe()
    {
        int ownerThreadId = Environment.CurrentManagedThreadId;
        int workerThreadId = await Task.Run(() => Environment.CurrentManagedThreadId);
        return $"{ownerThreadId}:{workerThreadId}:{ThreadPool.ThreadCount}";
    }
#endif

    [JSExport]
    public static async Task PrepareContent(byte[]? manifest)
    {
        if (manifest is null)
        {
#if AIBOU_PACKAGED
            throw new InvalidDataException("Packaged game is missing Content/manifest.json.");
#else
            return;
#endif
        }

        packages = new WebBundleContentProvider(
            manifest,
            "./Content/",
            static (url, expectedSha256, _) => WebPlatformInterop.FetchCachedBundleAsync(url, expectedSha256));
#if AIBOU_PACKAGED
        await using Stream source = await packages.OpenReadAsync("pak://Shaders/shaders.bin").ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer).ConfigureAwait(false);
        shaderArchive = buffer.ToArray();
#endif
    }

    [JSExport]
    public static Task Initialize(int width, int height)
    {

        var builder = AibouHostBuilder.Create()
#if DEBUG && !AIBOU_PACKAGED
            .AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine)
#endif
            .UseWebGpuRHI(options =>
            {
                options.CanvasElementId = "game";
                options.InitialWidth = (uint)width;
                options.InitialHeight = (uint)height;
                options.Bridge = new BrowserWebGpuBridge();
            })
#if AIBOU_PACKAGED
            .UsePackagedShaderArchive(shaderArchive ?? throw new InvalidDataException("Packaged game is missing Shaders/shaders.bin."))
#endif
            .UseWebAudio(new BrowserWebAudioBridge())
            .AddContentSystem(options => options.ContentRoot = "/")
            .AddRenderGraph(options =>
            {
                options.Width = (uint)width;
                options.Height = (uint)height;
                options.UseDefault3DPasses = false;
                options.ClearColor = Game.CornflowerBlue;
            })
            .AddUiOverlay()
            .UseFrameMiddleware(sp => new GameLoop(game, sp));

        if (packages is not null)
        {
            WebBundleContentProvider provider = packages;
            builder.AddContentProvider(_ => provider);
        }

        host = builder.Build();
        host.Start();
        loop = host.Services.GetRequiredService<GameLoop>();
        renderer = host.Services.GetRequiredService<RendererSubsystem>();
        host.Services.GetRequiredService<UiOverlayPass>().Warmup(renderer);
        return Task.CompletedTask;
    }

    [JSExport]
    public static Task LoadContent(byte[]? looseMaterial)
    {
        if (looseMaterial is not null)
        {
            File.WriteAllBytes("/Player.aiboumat", looseMaterial);
        }
        return game.LoadContentAsync(host.Services.GetRequiredService<IContentManager>(), looseMaterial is null ? "pak://" : "");
    }

#if DEBUG && !AIBOU_PACKAGED
    [JSExport]
    public static Task<bool> ReloadMaterial(byte[] bytes) =>
        host.Services.GetRequiredService<IContentManager>().ReloadFromBytesAsync("Player.aiboumat", bytes);
#endif

    [JSExport]
    public static Task Frame(double delta, double move, bool pressed, int width, int height)
    {
        if (renderer.Options.Width != width || renderer.Options.Height != height)
        {
            renderer.Resize((uint)width, (uint)height);
        }

        loop.SetInput((float)move, pressed);
        host.Tick(delta);
        return Task.CompletedTask;
    }

}
