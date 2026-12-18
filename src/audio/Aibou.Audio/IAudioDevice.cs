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
    /// Updates the world-space position and orientation of the audio listener.
    /// </summary>
    void SetListener(Vector3 position, Quaternion rotation);

    /// <summary>
    /// Gets or sets the master output gain scalar in the range <c>[0, 4]</c>.
    /// </summary>
    float MasterVolume { get; set; }
}
