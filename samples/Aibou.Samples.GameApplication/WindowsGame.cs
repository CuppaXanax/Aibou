using Aibou.Audio.XAudio2;
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.GameApplication;
using Aibou.Development;
using Aibou.Platform.Windows;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rendering.Shaders;
using Aibou.RHI.D3D12;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows10.0")]

namespace Aibou.Samples.GameApplication;

public static class WindowsGame
{
    public static void Run(GameApplicationBuilder app, Game game)
    {
        using var application = Create(app, game);
        application.RunMain();
    }

    public static Aibou.GameApplication.GameApplication Create(GameApplicationBuilder app, Game game)
    {
        var builder = app.HostBuilder;
        var settings = app.GetConfigurationSnapshot();
        GameApplicationEnvironment environment = app.Environment;
        string contentRoot = environment.IsDevelopment
            ? SourceContentRoot()
            : Path.Combine(AppContext.BaseDirectory, "Content");
        string prefix = environment.ContentPrefix;
        if (environment.IsDevelopment)
        {
            builder.AddDevelopmentHotReload(o => o.OnReloadError = Console.Error.WriteLine);
        }
        builder.AddContentSystem(o => o.ContentRoot = contentRoot);
        string packageDirectory = Path.Combine(AppContext.BaseDirectory, "Content");
        bool hasPackage = File.Exists(Path.Combine(packageDirectory, "manifest.json"));
        if (hasPackage)
        {
            builder.AddContentProvider(_ =>
                new MultiPakContentProvider(packageDirectory, PakCompressionCodecs.CreateRegistry()));
        }

        if (environment.IsPackaged && !hasPackage)
        {
            throw new InvalidDataException("Packaged game is missing Content\\manifest.json.");
        }
        builder
            .UseWindowsPlatform(options =>
            {
                options.Title = settings.Name;
                options.Width = 1280;
                options.Height = 720;
            })
            .UseD3D12RHI();
        if (environment.IsPackaged)
        {
            builder.UsePackagedShaderArchive();
        }
        builder.UseXAudio2()
            .AddRenderGraph(options =>
            {
                options.ClearColor = Game.CornflowerBlue;
                options.UseDefault3DPasses = false;
            })
            .AddUiOverlay()
            .UseFrameMiddleware(services => new GameLoop(game, services));
        builder.AddSingleton<ISessionInspector>(new GameInspector(game));
        builder.AddSubsystem(services => new GameStartupSubsystem(game, services, prefix), "Default", executionOrder: 101);
        return app.Build();
    }

    private static string SourceContentRoot([System.Runtime.CompilerServices.CallerFilePath] string source = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "Content"));

    private sealed class GameStartupSubsystem(Game game, IAibouServiceProvider services, string contentPrefix) : IEngineSubsystem
    {
        public string Name => "Aibou.Samples.GameApplication.Startup";
        public int ExecutionOrder => 101;
        public void Initialize(IAibouServiceProvider _)
        {
            game.LoadContentAsync(services.GetRequiredService<IContentManager>(), contentPrefix).GetAwaiter().GetResult();
            services.GetRequiredService<UiOverlayPass>().Warmup(services.GetRequiredService<RendererSubsystem>());
        }
        public void Tick(FrameContext _) { }
        public void Shutdown() { }
        public void Dispose() { }
    }
}
