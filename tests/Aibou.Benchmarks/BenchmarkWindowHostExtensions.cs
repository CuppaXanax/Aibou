using System.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.RHI;

namespace Aibou.Benchmarks;

/// <summary>
/// Provides the windowed main loop helper used by interactive benchmark runners.
/// </summary>
internal static class BenchmarkWindowHostExtensions
{
    /// <summary>
    /// Binds the active <see cref="IRHIDevice"/> swapchain to the registered <see cref="IWindow"/> and runs the main loop on the calling OS thread until the window closes.
    /// </summary>
    public static void RunWithWindow(this IAibouHost host, Action<double>? onBeforeTick = null)
    {
        host.Start();
        var platform = host.Services.GetRequiredService<IPlatformSubsystem>();
        var rhi = host.Services.GetService<IRHIDevice>();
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
