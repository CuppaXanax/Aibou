using Aibou.Core.Hosting;

namespace Aibou.Audio.Linux;

/// <summary>Registers the SDL3-backed Linux audio subsystem with an Aibou host.</summary>
public static class LinuxAudioHostExtensions
{
    /// <summary>Registers the Linux audio device and software mixer subsystem.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Device ownership transfers to AibouHost through AddSubsystem.")]
    public static AibouHostBuilder UseLinuxAudio(this AibouHostBuilder builder, int maxVoices = 32)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var device = new LinuxAudioDevice(maxVoices);
        builder.AddSingleton<IAudioDevice>(device);
        builder.AddSingleton(device);
        builder.AddSubsystem(_ => device);
        return builder;
    }
}
