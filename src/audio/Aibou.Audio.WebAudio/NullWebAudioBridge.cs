namespace Aibou.Audio.WebAudio;

/// <summary>
/// Provides a no-op <see cref="IWebAudioBridge"/> implementation for non-browser unit tests.
/// </summary>
public sealed class NullWebAudioBridge : IWebAudioBridge
{
    /// <inheritdoc />
    public void InitAudio() { }

    /// <inheritdoc />
    public void LoadSound(int soundId, int sampleRate, int channels, float[] interleavedFloat32) { }

    /// <inheritdoc />
    public void UnloadSound(int soundId) { }

    /// <inheritdoc />
    public void PlayVoice(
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
        float pan = 0.0f) { }

    /// <inheritdoc />
    public void StopVoice(int slot) { }

    /// <inheritdoc />
    public void SetVoicePosition(int slot, float x, float y, float z) { }

    /// <inheritdoc />
    public void SetListener(float px, float py, float pz, float fx, float fy, float fz, float ux, float uy, float uz) { }

    /// <inheritdoc />
    public void SetMasterVolume(float volume) { }

    /// <inheritdoc />
    public void ShutdownAudio() { }
}
