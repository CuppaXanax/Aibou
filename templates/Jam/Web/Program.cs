using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Audio.Web;
using Aibou.Content;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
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
    private static UiOverlayPass ui = null!;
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
    public static void Initialize(int width, int height, byte[]? pak, byte[]? archive, bool capture)
    {
        if (capture)
        {
            shaders = ShaderVariantArchive.Capture("wgsl", new PrecompiledWgslShaderCompiler());
        }
        else if (RequiresArchive())
        {
            shaders = ShaderVariantArchive.Open("wgsl", archive ?? throw new InvalidDataException("Missing shaders.bin"));
        }

        var builder = AibouHostBuilder.Create()
            .UseWebGpuRhi(options =>
            {
                options.CanvasElementId = "game";
                options.InitialWidth = (uint)width;
                options.InitialHeight = (uint)height;
                options.Bridge = new BrowserWebGpuBridge();
                options.ShaderCompiler = shaders;
            })
            .UseWebAudio(new BrowserWebAudioBridge())
            .AddContentSystem()
            .AddRenderGraph(options =>
            {
                options.Width = (uint)width;
                options.Height = (uint)height;
                options.UseDefault3DPasses = false;
                options.ClearColor = Game.CornflowerBlue;
            })
            .AddUiOverlay();

        if (pak is not null)
        {
            builder.AddContentProvider(_ => new PakContentProvider(
                AibouPakArchive.Open(new MemoryStream(pak, writable: false))));
        }

        host = builder.Build();
        host.Start();
        Game.Content = host.Services.GetRequiredService<ContentManager>();
        renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ui = host.Services.GetRequiredService<UiOverlayPass>();
        ui.Warmup(renderer);
    }

    [JSExport]
    public static void Frame(double seconds, double delta, bool pressed, int width, int height)
    {
        if (renderer.Options.Width != width || renderer.Options.Height != height)
        {
            renderer.Resize((uint)width, (uint)height);
        }

        Game.Draw(ui, (float)seconds, pressed, width, height);
        host.Tick(delta);
    }
}
