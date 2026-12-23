using Aibou.Core.Hosting;

namespace Aibou.Audio.Sdl3;

/// <summary>Registers the SDL3-backed Linux audio subsystem with an Aibou host.</summary>
public static class Sdl3AudioHostExtensions
{
    /// <summary>Registers the Linux audio device and software mixer subsystem.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Device ownership transfers to AibouHost through AddSubsystem.")]
    public static AibouHostBuilder UseSdl3Audio(this AibouHostBuilder builder, int maxVoices = 32)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var device = new Sdl3AudioDevice(maxVoices);
        builder.AddSingleton<IAudioDevice>(device);
        builder.AddSingleton(device);
        builder.AddSubsystem(_ => device);
        return builder;
    }
}
