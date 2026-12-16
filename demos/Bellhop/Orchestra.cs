using Aibou.Audio;
using static System.MathF;

namespace Bellhop;

sealed class Orchestra
{
    const int Rate = 24000;
    readonly IAudioDevice audio;
    readonly Dictionary<Cue, SoundHandle> cues = [];
    readonly SoundHandle[] music;
    VoiceHandle playing;
    int track = -1;
    bool muted;

    public Orchestra(IAudioDevice device)
    {
        audio = device;
        music = [Register(Waltz(false)), Register(Waltz(true))];
        foreach (var cue in Enum.GetValues<Cue>())
        {
            var clip = new float[cue == Cue.Finale ? Rate * 2 : Rate];
            switch (cue)
            {
                case Cue.Hop:
                    Slide(clip, 230, 890, .15f);
                    break;
                case Cue.Dash:
                    Slide(clip, 480, 50, .21f, .18f);
                    break;
                case Cue.Toss:
                    Slide(clip, 950, 310, .16f, .045f);
                    break;
                case Cue.Catch:
                    Slide(clip, 620, 1240, .08f);
                    break;
                case Cue.Sting:
                    Slide(clip, 230, 45, .48f, .08f);
                    break;
                case Cue.Bank:
                    Note(clip, 0, 83, .21f, .37f, 0);
                    break;
                case Cue.Ding:
                    Note(clip, 0, 74, .7f, .46f, 0);
                    break;
                case Cue.Piano:
                    Note(clip, 0, 62, .58f, .33f, 0);
                    break;
                case Cue.Clear:
                    Run(clip, .07f, 69, 76, 81, 88);
                    break;
                case Cue.Alarm:
                    Run(clip, .09f, 57, 56);
                    break;
                case Cue.Page:
                    Run(clip, .08f, 74, 81);
                    break;
                case Cue.Letter:
                    Run(clip, .12f, 81, 83, 86, 90);
                    break;
                case Cue.Chord:
                    Run(clip, .045f, 50, 57, 62, 65, 69, 76);
                    break;
                case Cue.Finale:
                    Run(clip, .14f, 62, 69, 74, 78, 81, 86, 85, 81, 86);
                    break;
            }
            cues[cue] = Register(clip);
        }
    }

    public void Update(Shift g, bool toggle)
    {
        if (toggle)
        {
            muted = !muted;
        }

        audio.MasterVolume = muted ? 0 : g.Paused ? .26f : .84f;
        int next = g.Scene switch { Act.Alarms or Act.Midnight => 1, Act.Lost => -1, _ => 0 };
        if (track == next)
        {
            return;
        }

        if (track >= 0)
        {
            audio.Stop(playing);
        }

        track = next;
        if (next >= 0)
        {
            playing = audio.Play(music[next], new(Volume: .68f, Pitch: 1, Loop: true));
        }
    }

    public void Play(Cue cue, float pitch) => audio.Play(cues[cue], new(Volume: .82f, Pitch: pitch));

    // Six eighths to the bar. The same phrase returns in the faster clockwork arrangement.
    static float[] Waltz(bool chase)
    {
        int[] roots = [50, 46, 43, 45, 50, 53, 52, 45, 46, 48, 53, 50, 43, 46, 45, 45];
        int[] thirds = [3, 4, 3, 4, 3, 4, 3, 4, 4, 4, 4, 3, 3, 4, 4, 4];
        int[] tune =
        [
            74, 0, 69, 72, 74, 77,    81, 0, 77, 0, 74, 72,
            70, 0, 67, 69, 70, 74,    73, 0, 0, 69, 71, 73,
            74, 0, 69, 72, 74, 77,    84, 0, 81, 0, 79, 77,
            76, 0, 79, 82, 79, 76,    73, 0, 0, 0, 69, 72,
            74, 0, 77, 81, 82, 81,    79, 0, 76, 0, 72, 76,
            77, 0, 81, 84, 81, 77,    76, 0, 74, 0, 69, 65,
            67, 0, 70, 74, 79, 77,    74, 0, 70, 0, 74, 77,
            76, 0, 73, 69, 73, 76,    81, 0, 0, 0, 76, 73
        ];
        float eighth = chase ? .175f : .245f;
        var pcm = new float[(int)Round(Rate * tune.Length * eighth)];
        var random = new Random(111);
        for (int j = 0; j < tune.Length; ++j)
        {
            int bar = j / 6, beat = j % 6, root = roots[bar];
            float at = j * eighth;
            if (beat == 0 || chase && beat == 3)
            {
                Note(pcm, at, root - (beat == 0 ? 12 : 5), .48f, .25f, 1);
            }

            if (beat is 2 or 4)
            {
                Note(pcm, at, root + 12 + thirds[bar], .19f, .093f, 2);
                Note(pcm, at, root + (bar == 6 ? 18 : 19), .2f, .075f, 2);
            }
            if (tune[j] > 0)
            {
                Note(pcm, at, tune[j], .57f, .19f, chase ? 2 : 0);
                Note(pcm, at + eighth * 1.5f, tune[j], .33f, .042f, 0);
                if (chase)
                {
                    Note(pcm, at, tune[j] - 12, .25f, .128f, 0);
                }
            }
            if (beat == 0 || chase || beat == 4)
            {
                for (int k = 0; k < 1800; k++)
                {
                    float u = k / 1800f, tap = beat == 0 ? Sin(56 * u - 19 * u * u) * .16f : 0;
                    pcm[(int)(at * Rate) + k] += (tap + (random.NextSingle() - .5f) * .09f) * Exp(-6 * u);
                }
            }
        }
        return pcm;
    }

    static void Run(float[] pcm, float spacing, params ReadOnlySpan<int> keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            Note(pcm, spacing * i, keys[i], .55f, .26f, 0);
        }
    }

    static void Note(float[] pcm, float at, int key, float seconds, float gain, int voice)
    {
        float hz = 440 * Pow(2, (key - 69) / 12f);
        int start = (int)Round(at * Rate);
        int count = (int)(seconds * Rate);
        bool loop = pcm.Length > Rate * 2;
        if (!loop)
        {
            count = Math.Min(count, pcm.Length - start);
        }

        for (int i = 0; i < count; ++i)
        {
            float t = i / (float)Rate, u = i / (float)count, a = Tau * hz * t;
            float wave = voice switch
            {
                0 => Sin(a + .68f * Sin(a * 2.013f) * Exp(-11 * t)) + .24f * Sin(a * 3.98f) * Exp(-13 * t),
                1 => Sin(a) + .49f * Sin(a * 2) + .13f * Sin(a * 3),
                _ => Sin(a + .09f * Sin(32 * t)) + .41f * Sin(3 * a) + .14f * Sin(5 * a)
            };
            float envelope = Min(1, t * 190) * Exp(-3.9f * u) * Min(1, (1 - u) * 15);
            pcm[(start + i) % pcm.Length] += wave * envelope * gain;
        }
    }

    static void Slide(float[] pcm, float from, float to, float seconds, float noise = 0)
    {
        var random = new Random(76);
        float phase = 0;
        for (int i = 0; i < Rate * seconds; i++)
        {
            float u = i / (Rate * seconds);
            phase += Tau * float.Lerp(from, to, u) / Rate;
            pcm[i] = (.24f * Sin(phase) + (random.NextSingle() - .5f) * noise) * (1 - u);
        }
    }

    SoundHandle Register(float[] pcm)
    {
        using var stream = new MemoryStream(44 + pcm.Length * 2);
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + pcm.Length * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(pcm.Length * 2);
        foreach (float sample in pcm)
        {
            w.Write((short)(Math.Clamp(sample, -1, 1) * 32767));
        }

        return audio.LoadSound(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }
}
