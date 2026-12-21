using System.Buffers.Binary;
using Aibou.Audio;
using static System.MathF;

namespace ClayFace;

enum Sound { Stretch, Boing, Reset, Blink, Chime }

sealed class Sounds
{
    readonly IAudioDevice device;
    readonly SoundHandle[] clips = new SoundHandle[5];

    public Sounds(IAudioDevice device)
    {
        this.device = device;
        const int rate = 24000;
        foreach (var sound in Enum.GetValues<Sound>())
        {
            float duration = sound switch
            {
                Sound.Stretch => .19f, Sound.Blink => .063f, Sound.Reset => 1.22f, _ => .61f
            };
            var pcm = new byte[2 * (int)(rate * duration)];
            float phase = 0;
            for (int i = 0; i < pcm.Length / 2; i++)
            {
                float t = (float)i / rate;
                float u = t / duration;
                float frequency = sound switch
                {
                    Sound.Stretch => 241 + 287 * u + 22 * Sin(147 * t),
                    Sound.Blink => 870 - 591 * u,
                    Sound.Chime => u < .17f ? 784 : 1175,
                    _ => (sound == Sound.Reset ? 139 : 235) * (1 + .83f * Cos(43 * t) * Exp(-4 * t))
                };
                phase += Tau * frequency / rate;
                float wave = Sin(phase) + .23f * Sin(phase * 2.01f);
                if (sound == Sound.Reset)
                {
                    wave += .59f * Sin(.5f * phase) + .32f * Sin(phase * 1.51f);
                }
                float volume = sound is Sound.Blink or Sound.Stretch ? .09f : .35f;
                float sample = wave * volume * Min(t * 240, 1) * (1 - u) * (1 - u);
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(i * 2), (short)(sample * 32767));
            }
            clips[(int)sound] = device.LoadPcmSound(new Wav16PcmData(rate, 1, pcm));
        }
    }

    public void Play(Sound sound, float pitch) => device.Play(clips[(int)sound], new(Volume: .86f, Pitch: pitch));
}
