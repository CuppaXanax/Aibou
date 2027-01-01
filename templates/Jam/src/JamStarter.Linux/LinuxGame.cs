using Aibou.Audio.Sdl3;
using Aibou.Content;
using Aibou.Content.Compression;
using Aibou.Content.Pak;
using Aibou.Core.Hosting;
using Aibou.GameApplication;
using Aibou.Development;
using Aibou.Platform;
using Aibou.Platform.Linux;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.RHI;
using Aibou.RHI.Vulkan;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

namespace JamStarter;

public static class LinuxGame
{
    public static GameApplication Create(GameApplicationBuilder app, Game game)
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
            throw new InvalidDataException("Packaged game is missing Content/manifest.json.");
        }
        builder
            .UseLinuxPlatform(options =>
            {
                options.Title = settings.Name;
                options.Width = 1280;
                options.Height = 720;
            })
            .UseVulkanRHI((options, services) =>
            {
                options.InitialWidth = 1280;
                options.InitialHeight = 720;
                if (services.GetService<IWindow>() is LinuxWindow linuxWindow)
                {
                    options.AdditionalInstanceExtensions = linuxWindow.GetRequiredVulkanInstanceExtensions();
                    options.SurfaceFactory = linuxWindow.CreateVulkanSurface;
                }
            });
        if (environment.IsPackaged)
        {
            builder.UsePackagedShaderArchive();
        }
        builder.UseSdl3Audio()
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
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "Content"));

    private sealed class GameStartupSubsystem(Game game, IAibouServiceProvider services, string contentPrefix) : IEngineSubsystem
    {
        public string Name => "JamStarter.GameStartup";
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
