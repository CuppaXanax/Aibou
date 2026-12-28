using Aibou.Core.Hosting;

namespace Aibou.Platform.Web;

/// <summary>
/// Registers the WebAssembly / HTML canvas platform subsystem with <see cref="AibouHostBuilder"/>.
/// </summary>
public static class WebPlatformHostExtensions
{
    /// <summary>Registers the browser-based Web platform subsystem with the host.</summary>
    public static AibouHostBuilder UseWebPlatform(
        this AibouHostBuilder builder,
        Action<WindowOptions>? configure = null,
        string canvasElementId = "aibou-canvas")
    {
        var opts = new WindowOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSubsystem(_ => new WebPlatformSubsystem(opts, canvasElementId));
        builder.AddSingleton<IPlatformSubsystem>(sp => sp.GetRequiredService<WebPlatformSubsystem>());
        builder.AddSingleton<IWindow>(sp => sp.GetRequiredService<WebPlatformSubsystem>().Window);
        builder.AddSingleton<IInputState>(sp => sp.GetRequiredService<WebPlatformSubsystem>().Input);
        builder.AddSingleton<IAccessibilitySettings>(sp => sp.GetRequiredService<WebPlatformSubsystem>().AccessibilitySettings);
        builder.AddSingleton<IPlatformAccessibilityTransport>(
            sp => sp.GetRequiredService<WebPlatformSubsystem>().AccessibilityTransport);
        builder.AddSingleton<IClipboard>(sp => sp.GetRequiredService<WebPlatformSubsystem>().Clipboard);
        builder.AddSingleton<IPlatformNavigation>(sp => sp.GetRequiredService<WebPlatformSubsystem>().Navigation);
        builder.AddSingleton<WebNavigationService>(sp => sp.GetRequiredService<WebPlatformSubsystem>().Navigation);
        return builder;
    }
}
