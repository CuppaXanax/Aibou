using System.Diagnostics;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using Aibou.Audio.WebAudio;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Drawing.Software;
using Aibou.Platform;
using Aibou.Platform.Web;
using Aibou.Plugin.Jolt;
using Aibou.Rendering;
using Aibou.RHI.WebGpu;
using Aibou.Surfaces;

namespace PocketDesk.Web;

[SupportedOSPlatform("browser")]
public static partial class WebPocketDeskApp
{
    private static readonly CartridgeHttpContentProvider ContentProvider = new();
    private static readonly List<Cartridge> Cartridges = [];
    private static IAibouHost? _host;
    private static RendererSubsystem? _renderer;
    private static global::PocketDesk.PocketDesk? _desk;
    private static IPlatformSubsystem? _platform;
    private static IDropTargetHost? _dropHost;
    private static CartridgeDropTarget? _dropTarget;
    private static uint _width;
    private static uint _height;

    [JSExport]
    public static async Task Initialize(int width, int height)
    {
        _width = (uint)Math.Max(1, width);
        _height = (uint)Math.Max(1, height);
        BrowserWebAudioBridge audioBridge = await BrowserWebAudioBridge.InitializeAsync("../_content/Aibou.Audio.WebAudio/aibou-audio.js");
        _host = AibouHostBuilder.Create()
            .UsePlugin<JoltPhysicsPlugin>()
            .UseWebPlatform(o =>
            {
                o.Title = "AIBOU / POCKET DESK";
                o.Width = _width;
                o.Height = _height;
            })
            .UseWebGpuRHI(o =>
            {
                o.CanvasElementId = "aibou-canvas";
                o.InitialWidth = _width;
                o.InitialHeight = _height;
                o.Bridge = new BrowserWebGpuBridge();
            })
            .UseWebAudio(audioBridge)
            .UseSoftwareDrawing()
            .AddContentSystem()
            .AddContentProvider(_ => ContentProvider)
            .AddSingleton(sp => new GameBoyCartridgeImporter(sp.GetRequiredService<IDrawingSurfaceFactory>()))
            .AddStandard3DRenderer(o =>
            {
                o.Width = _width;
                o.Height = _height;
                o.EnableTemporalJitter = false;
                o.EnableProbeGi = false;
                o.EnableBloom = true;
                o.EnableFxaa = false;
                o.EnableSsao = true;
                o.ShadowMapSize = 1024;
                o.ShadowDistance = 64;
                o.MaxShadowedSpotLights = 0;
            })
            .Build();
        _host.Start();
        _renderer = _host.Services.GetRequiredService<RendererSubsystem>();
        _platform = _host.Services.GetRequiredService<IPlatformSubsystem>();
        _dropHost = _platform.Window as IDropTargetHost;
        _dropTarget = new CartridgeDropTarget(
            _host.Services.GetRequiredService<GameBoyCartridgeImporter>(),
            cartridge => _desk?.QueueCartridge(cartridge),
            hovering => _desk?.SetDropHover(hovering));
        if (_dropHost is not null)
        {
            _dropHost.DropTarget = _dropTarget;
        }
        await _host.Services.GetRequiredService<WebPlatformSubsystem>()
            .InitializeBrowserAsync("../_content/Aibou.Platform.Web/aibou-platform.js");
    }

    [JSExport]
    public static async Task RegisterCartridge(string uri, byte[] bytes)
    {
        if (_host is null || bytes.Length == 0)
        {
            return;
        }

        ContentProvider.Register(uri, bytes);
        var importer = _host.Services.GetRequiredService<GameBoyCartridgeImporter>();
        Cartridge cart = await importer.LoadAsync(ContentProvider, uri);
        Cartridges.Add(cart);
        if (Cartridges.Count == 2 || Cartridges.Count == 3)
        {
            _desk?.Dispose();
            _desk = new global::PocketDesk.PocketDesk(
                _host.Services,
                [.. Cartridges],
                purple: false,
                starts => new global::PocketDesk.JoltCartPhysics(_host.Services, starts));
        }
    }

    [JSExport]
    public static Task<double> StepFrame(float dt, int width, int height)
    {
        if (_host is null || _renderer is null || _desk is null || _platform is null)
        {
            return Task.FromResult(0d);
        }

        if (width > 0 && height > 0 && (_width != width || _height != height))
        {
            _width = (uint)width;
            _height = (uint)height;
            _renderer.Resize(_width, _height);
        }

        long start = Stopwatch.GetTimestamp();
        _desk.Tick(_platform.Input, Math.Clamp(dt, 0, .1f));
        _desk.Present();
        _host.Tick(Math.Clamp(dt, 0, .1f));
        return Task.FromResult((Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency);
    }

    [JSExport]
    public static Task<int> GetActiveCartridge() => Task.FromResult(_desk?.Active ?? -1);

    [JSExport]
    public static void Shutdown()
    {
        if (_dropHost is IDropTargetHost dropHost && dropHost.DropTarget == _dropTarget)
        {
            dropHost.DropTarget = null;
        }
        _dropTarget?.Dispose();
        _desk?.Dispose();
        _host?.Dispose();
        _dropTarget = null;
        _dropHost = null;
        _desk = null;
        _renderer = null;
        _platform = null;
        _host = null;
        Cartridges.Clear();
    }
}

internal sealed class CartridgeHttpContentProvider : IContentProvider
{
    private readonly Dictionary<string, byte[]> _cartridges = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "PocketDesk HTTP cartridge cache";

    public bool CanHandle(string uri) => _cartridges.ContainsKey(uri);

    public void Register(string uri, byte[] bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        ArgumentNullException.ThrowIfNull(bytes);
        _cartridges[uri] = bytes;
    }

    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_cartridges.TryGetValue(uri, out byte[]? bytes))
        {
            throw new FileNotFoundException($"Cartridge content was not registered: {uri}", uri);
        }

        return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
    }
}
