using System.Numerics;
using Aibou.Core.Hosting;

namespace Aibou.Audio;

/// <summary>
/// Defines a platform-independent audio playback subsystem supporting cooked Ogg Opus loading,
/// fixed-pool voice playback with zero steady-state allocations, and 3D listener/source spatialization.
/// </summary>
public interface IAudioDevice : IEngineSubsystem
{
    /// <summary>
    /// Decodes a cooked Ogg Opus byte span and registers it for playback.
    /// </summary>
    SoundHandle LoadSound(ReadOnlySpan<byte> oggOpus);

    /// <summary>Registers already-decoded PCM, for procedurally generated or streamed audio.</summary>
    SoundHandle LoadPcmSound(Wav16PcmData pcm);

    /// <summary>Stops voices using the sound and releases its decoded sample storage.</summary>
    bool UnloadSound(SoundHandle sound);

    /// <summary>
    /// Starts playback of <paramref name="sound"/> using a fixed voice pool with steal-oldest eviction.
    /// Steady-state calls allocate zero managed bytes.
    /// </summary>
    VoiceHandle Play(SoundHandle sound, in AudioPlayParams parameters);

    /// <summary>
    /// Immediately stops playback on the specified voice if it is still active.
    /// </summary>
    void Stop(VoiceHandle voice);

    /// <summary>
    /// Updates the world-space 3D position of an active spatial voice.
    /// </summary>
    void SetVoicePosition(VoiceHandle voice, Vector3 position);

    /// <summary>
    /// Sets the single listener, equivalent to passing one listener to <see cref="SetListeners"/>.
    /// </summary>
    void SetListener(Vector3 position, Quaternion rotation);

    /// <summary>
    /// Sets one to four world-space listeners. Spatial voices use the nearest listener and switch only when
    /// another listener is closer by more than <see cref="AudioListenerSelector.ListenerSwitchHysteresisMeters"/>.
    /// Changing listeners immediately re-evaluates active spatial voices without allocating.
    /// </summary>
    /// <exception cref="ArgumentException">The span does not contain between one and four listeners.</exception>
    void SetListeners(ReadOnlySpan<AudioListener> listeners);

    /// <summary>
    /// Gets or sets the master output gain scalar in the range <c>[0, 4]</c>.
    /// </summary>
    float MasterVolume { get; set; }

    /// <summary>Creates a bounded streaming PCM output queue.</summary>
    IPcmAudioStream CreatePcmStream(int sampleRate, int channels, int bufferSamples) =>
        new SilentPcmAudioStream(sampleRate, channels, bufferSamples);
}
