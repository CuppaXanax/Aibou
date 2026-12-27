using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Aibou.Audio.WebAudio;

/// <summary>
/// Implements <see cref="IWebAudioBridge"/> via <c>[JSImport]</c> calls into the static <c>aibou-audio.js</c> ES module.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed partial class BrowserWebAudioBridge : IWebAudioBridge
{
    private static bool _moduleLoaded;

    /// <summary>
    /// Imports the <c>aibou-audio.js</c> browser module and initializes the WebAudio context.
    /// </summary>
    public static async Task<BrowserWebAudioBridge> InitializeAsync(string moduleUrl = "../aibou-audio.js")
    {
        if (!_moduleLoaded)
        {
            await JSHost.ImportAsync("aibouAudio", moduleUrl);
            _moduleLoaded = true;
        }

        var bridge = new BrowserWebAudioBridge();
        bridge.InitAudio();
        return bridge;
    }

    /// <inheritdoc />
    public void InitAudio() => JsInitAudio();

    /// <inheritdoc />
    public void LoadSound(int soundId, int sampleRate, int channels, float[] interleavedFloat32) =>
        JsLoadSound(soundId, sampleRate, channels, interleavedFloat32);

    /// <inheritdoc />
    public void UnloadSound(int soundId) => JsUnloadSound(soundId);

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
        float pan = 0.0f) =>
        JsPlayVoice(slot, soundId, volume, pitch, loop, spatial, x, y, z, minDistance, maxDistance, pan);

    /// <inheritdoc />
    public void StopVoice(int slot) => JsStopVoice(slot);

    /// <inheritdoc />
    public void SetVoicePosition(int slot, float x, float y, float z) => JsSetVoicePosition(slot, x, y, z);

    /// <inheritdoc />
    public void SetListener(float px, float py, float pz, float fx, float fy, float fz, float ux, float uy, float uz) =>
        JsSetListener(px, py, pz, fx, fy, fz, ux, uy, uz);

    /// <inheritdoc />
    public void SetMasterVolume(float volume) => JsSetMasterVolume(volume);

    /// <inheritdoc />
    public void ShutdownAudio() => JsShutdownAudio();

    /// <inheritdoc />
    public int CreatePcmStream(int sampleRate, int channels, int bufferSamples) =>
        JsCreatePcmStream(sampleRate, channels, bufferSamples);

    /// <inheritdoc />
    public int SubmitPcmStream(int streamId, float[] interleavedFloat32) =>
        JsSubmitPcmStream(streamId, interleavedFloat32);

    /// <inheritdoc />
    public int GetPcmStreamQueuedSamples(int streamId) => JsGetPcmStreamQueuedSamples(streamId);

    /// <inheritdoc />
    public void SetPcmStreamVolume(int streamId, float volume) => JsSetPcmStreamVolume(streamId, volume);

    /// <inheritdoc />
    public void ResetPcmStream(int streamId) => JsResetPcmStream(streamId);

    /// <inheritdoc />
    public void DestroyPcmStream(int streamId) => JsDestroyPcmStream(streamId);

    [JSImport("initAudio", "aibouAudio")]
    private static partial void JsInitAudio();

    [JSImport("loadSound", "aibouAudio")]
    private static partial void JsLoadSound(int soundId, int sampleRate, int channels, [JSMarshalAs<JSType.Array<JSType.Number>>] float[] interleavedFloat32);

    [JSImport("unloadSound", "aibouAudio")]
    private static partial void JsUnloadSound(int soundId);

    [JSImport("playVoice", "aibouAudio")]
    private static partial void JsPlayVoice(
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
        float pan);

    [JSImport("stopVoice", "aibouAudio")]
    private static partial void JsStopVoice(int slot);

    [JSImport("setVoicePosition", "aibouAudio")]
    private static partial void JsSetVoicePosition(int slot, float x, float y, float z);

    [JSImport("setListener", "aibouAudio")]
    private static partial void JsSetListener(float px, float py, float pz, float fx, float fy, float fz, float ux, float uy, float uz);

    [JSImport("setMasterVolume", "aibouAudio")]
    private static partial void JsSetMasterVolume(float volume);

    [JSImport("shutdownAudio", "aibouAudio")]
    private static partial void JsShutdownAudio();

    [JSImport("createPcmStream", "aibouAudio")]
    private static partial int JsCreatePcmStream(int sampleRate, int channels, int bufferSamples);

    [JSImport("submitPcmStream", "aibouAudio")]
    private static partial int JsSubmitPcmStream(int streamId, [JSMarshalAs<JSType.Array<JSType.Number>>] float[] interleavedFloat32);

    [JSImport("getPcmStreamQueuedSamples", "aibouAudio")]
    private static partial int JsGetPcmStreamQueuedSamples(int streamId);

    [JSImport("setPcmStreamVolume", "aibouAudio")]
    private static partial void JsSetPcmStreamVolume(int streamId, float volume);

    [JSImport("resetPcmStream", "aibouAudio")]
    private static partial void JsResetPcmStream(int streamId);

    [JSImport("destroyPcmStream", "aibouAudio")]
    private static partial void JsDestroyPcmStream(int streamId);
}
