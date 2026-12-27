namespace Aibou.Audio.WebAudio;

/// <summary>
/// Abstracts JavaScript WebAudio calls made by <see cref="WebAudioDevice"/> so the subsystem can be tested outside a browser runtime.
/// </summary>
public interface IWebAudioBridge
{
    /// <summary>
    /// Initializes the underlying audio context and user-gesture resume listeners.
    /// </summary>
    void InitAudio();

    /// <summary>
    /// Uploads decoded interleaved 32-bit floating-point PCM samples for the specified sound identifier.
    /// </summary>
    void LoadSound(int soundId, int sampleRate, int channels, float[] interleavedFloat32);

    /// <summary>Stops voices using a sound and releases its browser-side decoded buffer.</summary>
    void UnloadSound(int soundId);

    /// <summary>
    /// Starts playback of <paramref name="soundId"/> on the specified voice pool slot.
    /// </summary>
    void PlayVoice(
        int slot,
        int soundId,
        float volume,
        float pitch,
        bool loop,
        bool spatial,
        float x,
        float y,
        float z,
        float minDistance,
        float maxDistance,
        float pan = 0.0f);

    /// <summary>
    /// Stops any active sound playing in <paramref name="slot"/>.
    /// </summary>
    void StopVoice(int slot);

    /// <summary>
    /// Updates the 3D position of the spatial panner bound to <paramref name="slot"/>.
    /// </summary>
    void SetVoicePosition(int slot, float x, float y, float z);

    /// <summary>
    /// Updates the 3D WebAudio listener position and orientation basis vectors.
    /// </summary>
    void SetListener(float px, float py, float pz, float fx, float fy, float fz, float ux, float uy, float uz);

    /// <summary>
    /// Sets the master output gain scalar.
    /// </summary>
    void SetMasterVolume(float volume);

    /// <summary>
    /// Stops all active voices and releases decoded sound buffers.
    /// </summary>
    void ShutdownAudio();

    /// <summary>Creates a bounded scheduled PCM stream, returning its bridge identifier.</summary>
    int CreatePcmStream(int sampleRate, int channels, int bufferSamples) => 0;

    /// <summary>Schedules interleaved float PCM samples and returns the number accepted.</summary>
    int SubmitPcmStream(int streamId, float[] interleavedFloat32) => 0;

    /// <summary>Gets the current queued interleaved sample count.</summary>
    int GetPcmStreamQueuedSamples(int streamId) => 0;

    /// <summary>Sets a PCM stream's output gain.</summary>
    void SetPcmStreamVolume(int streamId, float volume) { }

    /// <summary>Stops and clears a PCM stream.</summary>
    void ResetPcmStream(int streamId) { }

    /// <summary>Destroys a PCM stream.</summary>
    void DestroyPcmStream(int streamId) { }
}
