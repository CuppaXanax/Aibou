using Aibou.Core.Hosting;

namespace Aibou.Audio.Windows;

/// <summary>
/// Provides host builder registration helpers for the Windows XAudio2 audio subsystem.
/// </summary>
public static class WindowsAudioHostExtensions
{
    /// <summary>
    /// Registers <see cref="XAudio2AudioDevice"/> as the active <see cref="IAudioDevice"/> subsystem.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Device ownership transfers to AibouHost via AddSingleton and AddSubsystem.")]
    public static AibouHostBuilder UseWindowsAudio(this AibouHostBuilder builder, int maxVoices = 32)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var device = new XAudio2AudioDevice(maxVoices);
        builder.AddSingleton<IAudioDevice>(device);
        builder.AddSingleton(device);
        builder.AddSubsystem(_ => device);
        return builder;
    }
}
