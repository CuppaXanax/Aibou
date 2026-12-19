using System.Buffers.Binary;
using System.Numerics;
using Aibou.Audio;
using Lamplighters.Game;

namespace Lamplighters.Presentation;

sealed class AudioCues : IDisposable
{
    private const int SampleRate = 24000;
    private readonly IAudioDevice _device;
    private readonly SoundHandle _lantern;
    private readonly SoundHandle _gate;

    public AudioCues(IAudioDevice device)
    {
        _device = device;
        _lantern = device.LoadPcmSound(CreateTone(880f, .13f));
        _gate = device.LoadPcmSound(CreateTone(523.25f, .24f));
    }

    public void PlayLantern(Vector2 position) =>
        _device.Play(_lantern, new(Volume: .8f, Spatial: true, Position: new Vector3(position.X, .5f, position.Y)));

    public void PlayGate(Vector2 position) =>
        _device.Play(_gate, new(Volume: .75f, Spatial: true, Position: new Vector3(position.X, 1f, position.Y)));

    public void Dispose()
    {
        _device.UnloadSound(_lantern);
        _device.UnloadSound(_gate);
    }

    private static Wav16PcmData CreateTone(float frequency, float duration)
    {
        int frames = (int)(SampleRate * duration);
        byte[] pcm = new byte[frames * sizeof(short)];
        for (int i = 0; i < frames; i++)
        {
            float time = i / (float)SampleRate;
            float envelope = MathF.Min(1f, time * 90f) * MathF.Exp(-time * 18f);
            short sample = (short)(MathF.Sin(MathF.Tau * frequency * time) * envelope * 14000f);
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * sizeof(short)), sample);
        }

        return new Wav16PcmData(SampleRate, 1, pcm);
    }
}
