using Aibou.Core.Hosting;

namespace Aibou.Audio.Web;

/// <summary>
/// Provides host builder registration helpers for the browser WebAudio subsystem.
/// </summary>
public static class WebAudioHostExtensions
{
    /// <summary>
    /// Registers <see cref="WebAudioDevice"/> as the active <see cref="IAudioDevice"/> subsystem.
    /// </summary>
    public static AibouHostBuilder UseWebAudio(
        this AibouHostBuilder builder,
        IWebAudioBridge? bridge = null,
        int maxVoices = 32)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var device = new WebAudioDevice(bridge, maxVoices);
        builder.AddSingleton<IAudioDevice>(device);
        builder.AddSingleton(device);
        builder.AddSubsystem(_ => device);
        return builder;
    }
}
