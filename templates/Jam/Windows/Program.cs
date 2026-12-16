using System.Diagnostics;
using Aibou.Audio.Windows;
using Aibou.Content;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Jam;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

bool smoke = args.Contains("--smoke");
ShaderVariantArchive? shaders = null;
#if AIBOU_PACKAGED
string archivePath = Path.Combine(AppContext.BaseDirectory, "shaders.bin");
bool capture = smoke && args.Contains("--capture-shaders");
shaders = capture
    ? ShaderVariantArchive.Capture("dxil", new DxcShaderCompiler())
    : ShaderVariantArchive.Open("dxil", File.ReadAllBytes(archivePath));
#endif
var builder = AibouHostBuilder.Create();
if (!smoke)
{
    builder.UseWindowsPlatform(o =>
    {
        o.Title = Game.Title;
        o.Width = 1280;
        o.Height = 720;
    });
}

string pak = Path.Combine(AppContext.BaseDirectory, "Content", "content.pak");
if (File.Exists(pak))
{
    builder.AddContentProvider(_ => new PakContentProvider(AibouPakArchive.OpenFile(pak)));
}

using var host = builder
    .UseD3D12Rhi(o =>
    {
        o.ShaderCompiler = shaders;
        if (args.Contains("--software"))
        {
            o.AdapterPreference = RhiAdapterPreference.Software;
        }
    })
    .UseWindowsAudio()
    .AddContentSystem()
    .AddRenderGraph(o => o.ClearColor = Game.CornflowerBlue)
    .AddUiOverlay()
    .Build();
host.Start();
var rhi = host.Services.GetRequiredService<IRhiDevice>();
var renderer = host.Services.GetRequiredService<RendererSubsystem>();
var ui = host.Services.GetRequiredService<UiOverlayPass>();
Game.Content = host.Services.GetRequiredService<ContentManager>();
ui.Warmup(renderer);
var platform = host.Services.GetService<IPlatformSubsystem>();
if (platform != null)
{
    rhi.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);
}

var clock = Stopwatch.StartNew();
float time = 0;
try
{
    for (int frame = 0; smoke ? frame < 3 : !platform!.Window.IsClosing; frame++)
    {
        if (platform != null && platform.Window.TryConsumeResize(out uint w, out uint h) && w > 0 && h > 0)
        {
            renderer.Resize(w, h);
        }

        var input = platform?.Input;
        if (input?.WasKeyPressed(KeyCode.Escape) == true)
        {
            break;
        }

        bool pressed = smoke ? frame == 1 : platform!.Window.HasFocus &&
            (input!.IsKeyDown(KeyCode.Space) || input.IsMouseButtonDown(MouseButton.Left));
        float dt = smoke ? 1f / 60 : Math.Clamp((float)clock.Elapsed.TotalSeconds, .0001f, .05f);
        clock.Restart();
        time += dt;
        Game.Draw(ui, time, pressed, (int)renderer.Options.Width, (int)renderer.Options.Height);
        host.Tick(dt);
    }
    if (smoke)
    {
        rhi.WaitIdle();
        byte[] pixels = new byte[renderer.Options.Width * renderer.Options.Height * 4];
        if (!rhi.TryReadbackTexture2D(rhi.GetBackBufferTexture(), pixels, out _, out _) ||
            ui.QuadsDrawnLastFrame == 0 || ui.DroppedQuadsLastFrame != 0)
        {
            throw new InvalidOperationException("Starter HUD did not render.");
        }

        string firstPixel = Convert.ToHexString(pixels.AsSpan(0, 4));
        if (Environment.GetEnvironmentVariable("AIBOU_STARTER_REPORT") is not null && firstPixel != "6495EDFF")
        {
            throw new InvalidOperationException($"Unexpected starter clear color: {firstPixel}.");
        }

        Console.WriteLine($"Smoke passed. First pixel: {firstPixel}");
#if AIBOU_PACKAGED
        if (capture)
        {
            File.WriteAllBytes(archivePath, shaders.ToArray());
        }
#endif
    }
}
finally
{
    rhi.WaitIdle();
}
