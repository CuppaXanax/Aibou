using Aibou.Core.Hosting;

namespace Aibou.Platform.Windows;

/// <summary>
/// Registers the Windows platform windowing and input subsystem with <see cref="AibouHostBuilder"/>.
/// </summary>
public static class WindowsPlatformHostExtensions
{
    /// <summary>Performs the use windows platform operation.</summary>
    public static AibouHostBuilder UseWindowsPlatform(this AibouHostBuilder builder, Action<WindowOptions>? configure = null)
    {
        var opts = new WindowOptions();
        configure?.Invoke(opts);
        builder.AddSingleton(opts);
        builder.AddSubsystem(_ => new WindowsPlatformSubsystem(opts));
        builder.AddSingleton<IPlatformSubsystem>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>());
        builder.AddSingleton<IWindow>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>().Window);
        builder.AddSingleton<IInputState>(sp => sp.GetRequiredService<WindowsPlatformSubsystem>().Input);
        return builder;
    }
}
