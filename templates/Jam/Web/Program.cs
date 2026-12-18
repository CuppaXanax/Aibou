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
    public static bool RequiresArchive()
    {
#if AIBOU_PACKAGED
        return true;
#else
        return false;
#endif
    }

    [JSExport]
    public static byte[] ExportShaders() => shaders!.ToArray();

    [JSExport]
    public static void VerifyShaders() => shaders!.ThrowIfMissingVariants();

    [JSExport]
    public static void Initialize(int width, int height, byte[]? pak, byte[]? archive, bool capture, bool verify)
    {
        if (capture && verify)
        {
            throw new ArgumentException("Choose either shader capture or verification.");
        }
        if (capture)
        {
            shaders = ShaderVariantArchive.Capture("wgsl", new PrecompiledWgslShaderCompiler());
        }
        else if (RequiresArchive())
        {
            byte[] data = archive ?? throw new InvalidDataException("Missing shaders.bin");
            shaders = verify
                ? ShaderVariantArchive.OpenForVerification("wgsl", data)
                : ShaderVariantArchive.Open("wgsl", data);
        }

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
            builder.AddContentProvider(_ => new PakContentProvider(
                AibouPakArchive.Open(new MemoryStream(pak, writable: false))));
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
}
