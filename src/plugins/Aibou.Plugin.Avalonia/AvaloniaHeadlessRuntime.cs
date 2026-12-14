using Avalonia;
using Avalonia.Headless;

namespace Aibou.Plugin.Avalonia;

/// <summary>
/// Provides a thread-safe one-time initialization guard and explicit UI-thread ownership checks for headless Avalonia
/// with Skia software rasterization.
/// </summary>
public static class AvaloniaHeadlessRuntime
{
    private static readonly Lock InitLock = new();
    private static bool s_initialized;
    private static int s_ownerThreadId = -1;
    private static bool s_isExternalHost;

    /// <summary>Gets a value indicating whether the headless Avalonia runtime has been initialized.</summary>
    public static bool IsInitialized => Volatile.Read(ref s_initialized);

    /// <summary>Gets the managed thread ID that owns the Avalonia UI dispatcher, or <c>-1</c> if uninitialized.</summary>
    public static int OwnerThreadId => Volatile.Read(ref s_ownerThreadId);

    /// <summary>
    /// Gets a value indicating whether an existing <see cref="Application.Current"/> was already present before
    /// <see cref="EnsureInitialized"/> was called (for example, when Aibou is embedded inside a native desktop Avalonia editor).
    /// </summary>
    public static bool IsHostedExternally => Volatile.Read(ref s_isExternalHost);

    /// <summary>
    /// Ensures the headless Avalonia runtime is initialized with the Skia software rasterizer on the calling thread.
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
                Volatile.Write(ref s_isExternalHost, false);
            }
            else
            {
                Volatile.Write(ref s_isExternalHost, true);
            }

            Volatile.Write(ref s_ownerThreadId, Environment.CurrentManagedThreadId);
            Volatile.Write(ref s_initialized, true);
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the current thread is the Avalonia UI dispatcher thread.
    /// </summary>
    public static bool CheckUiThread()
    {
        int owner = Volatile.Read(ref s_ownerThreadId);
        return owner == -1 || Environment.CurrentManagedThreadId == owner;
    }

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> if called from a thread other than the Avalonia UI thread that initialized the runtime.
    /// </summary>
    /// <param name="operation">Diagnostic name of the operation being guarded.</param>
    public static void VerifyUiThread(string operation)
    {
        int owner = Volatile.Read(ref s_ownerThreadId);
        int current = Environment.CurrentManagedThreadId;
        if (owner != -1 && current != owner)
        {
            throw new InvalidOperationException(
                $"Avalonia operation '{operation}' must run on UI thread {owner}, but was called from thread {current}.");
        }
    }
}
