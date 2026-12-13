using Aibou.Core.Hosting;

namespace Aibou.Audio;

/// <summary>
/// Provides host builder registration helpers for platform-neutral audio subsystems.
/// </summary>
public static class AudioHostExtensions
{
    /// <summary>
    /// Registers <see cref="NullAudioDevice"/> as the active <see cref="IAudioDevice"/> subsystem.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Device ownership transfers to AibouHost via AddSingleton and AddSubsystem.")]
    public static AibouHostBuilder AddNullAudio(this AibouHostBuilder builder, int maxVoices = 32)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var device = new NullAudioDevice(maxVoices);
        builder.AddSingleton<IAudioDevice>(device);
        builder.AddSingleton(device);
        builder.AddSubsystem(_ => device);
        return builder;
    }
}
