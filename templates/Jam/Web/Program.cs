using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Audio.Web;
using Aibou.Content;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
#if DEBUG && !AIBOU_PACKAGED
using Aibou.Development;
#endif
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;

namespace Jam;

[SupportedOSPlatform("browser")]
public static partial class Program
{
    private static IAibouHost host = null!;
    private static RendererSubsystem renderer = null!;
    private static GameLoop loop = null!;
    private static readonly Game game = new();
    private static ShaderVariantArchive? shaders;

    public static void Main() { }

    [JSExport]
    public static bool IsPackaged()
    {
#if AIBOU_PACKAGED
        return true;
#else
        return false;
#endif
    }

    [JSExport]
    public static void Initialize(int width, int height, byte[]? pak)
    {
#if AIBOU_PACKAGED
        if (pak is null)
        {
            throw new InvalidDataException("Packaged game is missing Content/content.pak.");
        }
        shaders = ShaderVariantArchive.Open("wgsl", ReadPakAsset(pak, "Shaders/shaders.bin"));
#endif

        var builder = AibouHostBuilder.Create()
#if DEBUG && !AIBOU_PACKAGED
            .AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine)
#endif
            .UseWebGpuRhi(options =>
            {
                options.CanvasElementId = "game";
                options.InitialWidth = (uint)width;
                options.InitialHeight = (uint)height;
                options.Bridge = new BrowserWebGpuBridge();
                options.ShaderCompiler = shaders;
            })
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

        if (pak is not null)
        {
            builder.AddContentProvider(_ =>
                new PakContentProvider(AibouPakArchive.Open(new MemoryStream(pak, writable: false))));
        }

        host = builder.Build();
        host.Start();
        loop = host.Services.GetRequiredService<GameLoop>();
        renderer = host.Services.GetRequiredService<RendererSubsystem>();
        host.Services.GetRequiredService<UiOverlayPass>().Warmup(renderer);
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
    public static void Frame(double delta, double move, bool pressed, int width, int height)
    {
        if (renderer.Options.Width != width || renderer.Options.Height != height)
        {
            renderer.Resize((uint)width, (uint)height);
        }

        loop.SetInput((float)move, pressed);
        host.Tick(delta);
    }

    private static byte[] ReadPakAsset(byte[] pak, string path)
    {
        using AibouPakArchive archive = AibouPakArchive.Open(new MemoryStream(pak, writable: false));
        using Stream source = archive.OpenReadStream(path);
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }
}
