using System.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Rhi;

namespace Aibou.Runtime;

/// <summary>
/// Registers runtime application services (<see cref="GameClock"/>, <see cref="IAppLifecycle"/>, and <see cref="SceneStack"/>) and provides the standard windowed main loop.
/// </summary>
public static class RuntimeHostExtensions
{
    public static AibouHostBuilder AddRuntime(this AibouHostBuilder builder)
    {
        builder.AddSingleton(sp => new GameClock(sp.GetRequiredService<SimulationClock>()));
        builder.AddSingleton<IAppLifecycle>(_ => new AppLifecycle());
        builder.AddSubsystem(sp => new SceneStack(
            sp.GetRequiredService<GameClock>(),
            sp.GetRequiredService<IAppLifecycle>()));
        return builder;
    }

    /// <summary>
    /// Binds the active <see cref="IRhiDevice"/> swapchain to the registered <see cref="IWindow"/> and runs the main loop on the calling OS thread until the window closes.
    /// Automatically forwards window resize events to <see cref="RendererSubsystem"/>.
    /// </summary>
    public static void RunWithWindow(this IAibouHost host, Action<double>? onBeforeTick = null)
    {
        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetService<IRhiDevice>();
        var renderer = host.Services.GetService<RendererSubsystem>();

        rhi?.ConfigureSwapChain(platform.Window.NativeHandle, platform.Window.Width, platform.Window.Height);

        var sw = Stopwatch.StartNew();
        double lastTime = sw.Elapsed.TotalSeconds;

        while (!platform.Window.IsClosing)
        {
            double now = sw.Elapsed.TotalSeconds;
            double dt = System.Math.Max(0.0, now - lastTime);
            lastTime = now;

            if (platform.Window.TryConsumeResize(out uint w, out uint h))
            {
                renderer?.Resize(w, h);
            }

            onBeforeTick?.Invoke(dt);
            host.Tick(dt);
        }

        rhi?.WaitIdle();
    }
}
