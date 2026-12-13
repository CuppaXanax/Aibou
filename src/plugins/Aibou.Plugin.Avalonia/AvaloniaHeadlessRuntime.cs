using Avalonia;
using Avalonia.Headless;

namespace Aibou.Plugin.Avalonia;

/// <summary>
/// Provides a thread-safe one-time initialization guard for headless Avalonia with Skia software rasterization.
/// </summary>
public static class AvaloniaHeadlessRuntime
{
    private static readonly Lock InitLock = new();
    private static bool s_initialized;

    /// <summary>Gets a value indicating whether the headless Avalonia runtime has been initialized.</summary>
    public static bool IsInitialized => Volatile.Read(ref s_initialized);

    /// <summary>
    /// Ensures the headless Avalonia runtime is initialized with the Skia software rasterizer.
    /// Subsequent calls are no-ops.
    /// </summary>
    public static void EnsureInitialized()
    {
        if (Volatile.Read(ref s_initialized))
        {
            return;
        }

        lock (InitLock)
        {
            if (s_initialized)
            {
                return;
            }

            if (Application.Current is null)
            {
                _ = AppBuilder.Configure<AvaloniaHeadlessApp>()
                    .UseSkia()
                    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                    .SetupWithoutStarting();
            }

            Volatile.Write(ref s_initialized, true);
        }
    }
}
