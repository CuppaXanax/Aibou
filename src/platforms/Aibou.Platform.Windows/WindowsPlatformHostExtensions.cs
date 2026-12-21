using Aibou.Core.Hosting;

namespace Aibou.Platform.Windows;

/// <summary>
/// Registers the Windows platform windowing and input subsystem with <see cref="AibouHostBuilder"/>.
/// </summary>
public static class WindowsPlatformHostExtensions
{
    /// <summary>Registers the Windows platform subsystem with the host.</summary>
    public static AibouHostBuilder UseWindowsPlatform(this AibouHostBuilder builder, Action<WindowOptions>? configure = null)
    {
        var opts = new WindowOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSubsystem(services => new WindowsPlatformSubsystem(
            opts,
            services.GetService<AibouRunOptions>()?.Mode == AibouRunMode.Verify));
        builder.AddSingleton<IPlatformSubsystem>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>());
        builder.AddSingleton<IWindow>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>().Window);
        builder.AddSingleton<IInputState>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>().Input);
        builder.AddSingleton<IAccessibilitySettings>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>().AccessibilitySettings);
        builder.AddSingleton<IPlatformAccessibilityTransport>(
            sp => sp.GetRequiredService<WindowsPlatformSubsystem>().AccessibilityTransport);
        builder.AddSingleton<IClipboard>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>().Clipboard);
        return builder;
    }
}
