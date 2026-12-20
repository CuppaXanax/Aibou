using System.Buffers.Binary;
using Aibou.Audio;
using Aibou.Core.Hosting;

namespace PocketDesk;

public sealed class DeskAudio : IDisposable
{
    private const int Rate = 44100;
    private const int BlockSamples = Rate / 20;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "The host owns the audio device.")]
    private readonly IAudioDevice _audio;
    private readonly SoundHandle _tap;
    private readonly SoundHandle _latch;
    private readonly byte[][] _buffers = new byte[4][];
    private readonly SoundHandle[] _sounds = new SoundHandle[4];
    private readonly VoiceHandle[] _voices = new VoiceHandle[4];
    private int _slot;
    private int _offset;
    private float _dc;
    private bool _disposed;

    public DeskAudio(IAibouServiceProvider services)
    {
        _audio = services.GetRequiredService<IAudioDevice>();
        _tap = _audio.LoadPcmSound(MakeClick(false));
        _latch = _audio.LoadPcmSound(MakeClick(true));
        // Aibou's Windows backend pins PCM at load time. Reuse those buffers
        // rather than allocating a new sound handle for every emulator frame.
        for (int i = 0; i < _buffers.Length; i++)
        {
            _buffers[i] = new byte[BlockSamples * 2];
            _sounds[i] = _audio.LoadPcmSound(new Wav16PcmData(Rate, 1, _buffers[i]));
        }
    }

    public void Click(bool heavy)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _audio.Play(heavy ? _latch : _tap, new AudioPlayParams(Volume: .8f));
    }

    public void StopStream()
    {
        for (int i = 0; i < _voices.Length; i++)
        {
            if (_voices[i].IsValid)
            {
                _audio.Stop(_voices[i]);
                _voices[i] = default;
            }
        }
        _offset = 0;
        _dc = 0;
    }

    public void Stream(float[] mono44100)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (float sample in mono44100)
        {
            if (_offset == 0 && _voices[_slot].IsValid)
            {
                _audio.Stop(_voices[_slot]);
            }

            float value = float.IsFinite(sample) ? Math.Clamp(sample, -1f, 1f) : 0;
            _dc += .002f * (value - _dc);
            int edge = Math.Min(_offset, BlockSamples - 1 - _offset);
            Write(_buffers[_slot], _offset++, (value - _dc) * Math.Min(1f, edge / 24f));
            if (_offset < BlockSamples)
            {
                continue;
            }

            _voices[_slot] = _audio.Play(_sounds[_slot], new AudioPlayParams(Volume: .65f));
            _slot = (_slot + 1) % _buffers.Length;
            _offset = 0;
        }
    }

    private static Wav16PcmData MakeClick(bool heavy)
    {
        byte[] bytes = new byte[(heavy ? Rate / 7 : Rate / 15) * 2];
        var noise = new Random(42);
        for (int i = 0; i < bytes.Length / 2; i++)
        {
            float t = i / (float)Rate;
            float strike = t - (heavy ? .028f : .009f);
            float snap = noise.NextSingle() * 2 - 1;
            float s = (.38f * snap + .42f * MathF.Sin(MathF.Tau * 1680 * t)) * MathF.Exp(-360 * t);
            if (strike >= 0)
            {
                float ring = MathF.Sin(MathF.Tau * (heavy ? 235 : 780) * strike);
                s += .3f * snap * MathF.Exp(-240 * strike)
                    + (heavy ? .65f : .26f) * ring * MathF.Exp((heavy ? -55 : -115) * strike);
            }
            Write(bytes, i, s);
        }
        return new Wav16PcmData(Rate, 1, bytes);
    }

    private static void Write(byte[] bytes, int i, float sample) =>
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)(Math.Clamp(sample, -1f, 1f) * 32767));

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StopStream();
        _audio.UnloadSound(_tap);
        _audio.UnloadSound(_latch);
        foreach (SoundHandle sound in _sounds)
        {
            _audio.UnloadSound(sound);
        }

        _disposed = true;
    }
}
