using Aibou.Core.Hosting;
using Aibou.Input;
using Aibou.Platform;

namespace Aibou.Platform.Linux;

/// <summary>Registers the SDL3 Linux platform subsystem and its window and input services.</summary>
public static class LinuxPlatformHostExtensions
{
    /// <summary>Registers the Linux SDL3 platform subsystem with the host.</summary>
    public static AibouHostBuilder UseLinuxPlatform(this AibouHostBuilder builder, Action<WindowOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new WindowOptions();
        configure?.Invoke(options);
        builder.AddSingleton(options);
        builder.AddSingleton<ISessionInput>(_ => new SimulatedInputState());
        builder.AddSubsystem(services =>
        {
            AibouRunMode mode = services.GetService<AibouRunOptions>()?.Mode ?? AibouRunMode.Normal;
            return new LinuxPlatformSubsystem(
                options,
                windowless: mode != AibouRunMode.Normal,
                mode == AibouRunMode.Session ? (IInputState)services.GetRequiredService<ISessionInput>() : null);
        });
        builder.AddSingleton<IPlatformSubsystem>(services => services.GetRequiredService<LinuxPlatformSubsystem>());
        builder.AddSingleton<IWindow>(services => services.GetRequiredService<LinuxPlatformSubsystem>().Window);
        builder.AddSingleton<IInputState>(services => services.GetRequiredService<LinuxPlatformSubsystem>().Input);
        builder.AddSingleton<IAccessibilitySettings>(services => services.GetRequiredService<LinuxPlatformSubsystem>().AccessibilitySettings);
        builder.AddSingleton<IPlatformAccessibilityTransport>(services => services.GetRequiredService<LinuxPlatformSubsystem>().AccessibilityTransport);
        builder.AddSingleton<IClipboard>(services => services.GetRequiredService<LinuxPlatformSubsystem>().Clipboard);
        return builder;
    }
}
