using Aibou.Audio;
using static System.MathF;

namespace Aibou.Playground;

// Every cue is synthesized at startup: band-limited sines, filtered noise, smooth envelopes, soft saturation.
sealed class Audio
{
    const int Rate = 44100;
    readonly IAudioDevice device;
    readonly Dictionary<Sound, SoundHandle> bank = [];
    readonly Dictionary<Sound, VoiceHandle> loops = [];
    readonly Random jitter = new(715);

    public Audio(IAudioDevice audio, bool mute)
    {
        device = audio;
        device.MasterVolume = mute ? 0 : .8f;
        var cues = Enum.GetValues<Sound>();
        var waves = cues.AsParallel().AsOrdered().Select(Synthesize).ToArray();
        for (int i = 0; i < cues.Length; i++)
        {
            bank[cues[i]] = device.LoadSound(waves[i]);
        }
    }

    public void Play(Sound cue)
    {
        float spread = cue switch
        {
            Sound.Step or Sound.Hit => .12f,
            Sound.Click or Sound.Freeze => .03f,
            Sound.Blue or Sound.Orange or Sound.Warp => .04f,
            _ => .07f
        };
        float volume = cue is Sound.Step or Sound.Hit ? .8f + .2f * jitter.NextSingle() : 1;
        device.Play(bank[cue], new(volume, 1 - spread / 2 + spread * jitter.NextSingle()));
    }

    public void Update(Playground game)
    {
        Toggle(Sound.Music, game.Music);
        Toggle(Sound.Hum, !game.Menu && game.Held != null);
        Toggle(Sound.Jet, !game.Menu && game.Thrust && game.Mounts.Any(m => !m.Balloon));
        void Toggle(Sound sound, bool enabled)
        {
            if (!enabled && loops.Remove(sound, out var voice))
            {
                device.Stop(voice);
            }

            if (enabled && !loops.ContainsKey(sound))
            {
                loops[sound] = device.Play(bank[sound], new(1, 1, true));
            }
        }
    }

    static byte[] Synthesize(Sound sound)
    {
        // Peak levels in dBFS: generous headroom, frequent cues sit lowest.
        (float[] pcm, float peak, bool loop) = sound switch
        {
            Sound.Click => (Click(), -16f, false),
            Sound.Step => (Step(), -20f, false),
            Sound.Freeze => (Freeze(), -12f, false),
            Sound.Punt => (Punt(), -8f, false),
            Sound.Blue => (Blue(), -12f, false),
            Sound.Orange => (Orange(), -12f, false),
            Sound.Warp => (Warp(), -11f, false),
            Sound.Pop => (Pop(), -11f, false),
            Sound.Boom => (Boom(), -7f, false),
            Sound.Hit => (Hit(), -13f, false),
            Sound.Bounce => (Bounce(), -13f, false),
            Sound.Hum => (Hum(), -20f, true),
            Sound.Jet => (Jet(), -15f, true),
            _ => (Music(), -14f, true)
        };
        Finish(pcm, peak, loop);
        return Encode(pcm);
    }

    static float[] Click() => Render(.07f, t =>
        Ad(t, .003f, .012f) * (.7f * Sin(Tau * 1046.5f * t) + .2f * Sin(Tau * 523.25f * t))
        + .2f * Ad(t, .003f, .005f) * Sin(Tau * 2093f * t));

    static float[] Step()
    {
        var noise = new Noise(11);
        var band = new Filter(Pass.Band, 700, .8f);
        var low = new Filter(Pass.Low, 2200);
        var thump = Render(.16f, t => Sin(SweepPhase(t, 125, 68, .03f)) * Ad(t, .003f, .035f));
        var scuff = Render(.16f, t => low.Run(band.Run(noise.Pink())) * Ad(t, .004f, .028f));
        return Mix((1, thump), (.45f, scuff));
    }

    static float[] Freeze()
    {
        const float latch = .032f;
        var noise = new Noise(23);
        var band = new Filter(Pass.Band, 2600, 1.6f);
        var clack = Render(.12f, t => band.Run(noise.White()) * (Ad(t, .003f, .004f) + .7f * Ad(t - latch, .003f, .005f)));
        var metal = Render(.22f, t =>
            .6f * Damped(t, 640, .03f) + .4f * Damped(t, 1490, .018f) + .25f * Damped(t, 2380, .01f)
            + .8f * Damped(t - latch, 420, .04f) + .4f * Damped(t - latch, 980, .022f));
        var thunk = Render(.16f, t => Sin(SweepPhase(t - latch, 190, 110, .025f)) * Ad(t - latch, .003f, .04f));
        var glass = Render(.34f, t =>
        {
            float g = t - latch;
            return .5f * Ad(g, .004f, .16f) * (Sin(Tau * 1318.5f * g) + Sin(Tau * 1322.3f * g))
                + .5f * Ad(g, .004f, .1f) * Sin(Tau * 1975.5f * g)
                + .25f * Ad(g, .003f, .06f) * Sin(Tau * 2637f * g);
        });
        return Mix((.35f, clack), (.55f, metal), (.7f, thunk), (.5f, glass));
    }

    static float[] Punt()
    {
        var noise = new Noise(31);
        var low = new Filter(Pass.Low, 2000);
        var band = new Filter(Pass.Band, 250, .9f);
        var sub = Render(.75f, t => Saturate(Sin(SweepPhase(t, 90, 35, .1f)), 1.8f) * Ad(t, .004f, .2f));
        var knock = Render(.08f, t => Sin(SweepPhase(t, 200, 90, .015f)) * Ad(t, .003f, .018f));
        var air = Render(.6f, t => low.Run(noise.Pink(), 380 + 1900 * Exp(-t / .07f)) * Ad(t, .006f, .11f));
        var whump = Render(.3f, t => band.Run(noise.Pink()) * Ad(t, .005f, .06f));
        return Mix((1, sub), (.35f, knock), (.5f, air), (.25f, whump));
    }

    // Cool portal: falling resonant liquid sweep over a pure, glassy E fifth stack.
    static float[] Blue()
    {
        var noise = new Noise(41);
        var band = new Filter(Pass.Band, 3000, 3.2f);
        var air = Render(.42f, t =>
            band.Run(noise.Pink(), (900 + 2300 * Exp(-t / .07f)) * (1 + .12f * Sin(Tau * 27 * t))) * Ad(t, .008f, .12f));
        var chord = Render(.42f, t =>
            Ad(t, .006f, .16f) * (Sin(SweepPhase(t, 679, 659.25f, .03f)) + .7f * Sin(SweepPhase(t, 1017, 987.77f, .03f))
                + .45f * Sin(SweepPhase(t, 1358, 1318.5f, .03f)))
            + .4f * Ad(t, .006f, .2f) * Sin(Tau * 661.6f * t));
        return Mix((.6f, air), (.55f, chord));
    }

    // Warm portal: rising, rounder sweep over a gently saturated A fifth stack.
    static float[] Orange()
    {
        var noise = new Noise(43);
        var band = new Filter(Pass.Band, 450, 2.4f);
        var low = new Filter(Pass.Low, 3200);
        var air = Render(.42f, t =>
            low.Run(band.Run(noise.Pink(), (1700 - 1250 * Exp(-t / .08f)) * (1 + .1f * Sin(Tau * 21 * t)))) * Ad(t, .01f, .13f));
        var chord = Render(.42f, t =>
            Ad(t, .008f, .18f) * Saturate(Sin(SweepPhase(t, 427, 440, .03f)) + .6f * Sin(SweepPhase(t, 639, 659.25f, .03f))
                + .4f * Sin(SweepPhase(t, 854, 880, .03f)) + .35f * Sin(Tau * 438.2f * t), 1.4f));
        return Mix((.6f, air), (.55f, chord));
    }

    static float[] Warp()
    {
        var noise = new Noise(47);
        var band = new Filter(Pass.Band, 300, 1.3f);
        var whoosh = Render(.7f, t =>
        {
            float swell = Sin(PI * Min(t / .7f * 1.4f, 1));
            return band.Run(noise.Pink(), 300 + 2100 * swell * swell) * Ad(t, .09f, .2f);
        });
        var arp = Render(.7f, t =>
            .5f * Ad(t, .005f, .22f) * (Sin(Tau * 587.33f * t) + .3f * Sin(Tau * 589.4f * t))
            + .4f * Ad(t - .055f, .005f, .22f) * Sin(Tau * 880f * (t - .055f))
            + .3f * Ad(t - .11f, .005f, .22f) * Sin(Tau * 1174.66f * (t - .11f)));
        var glide = Render(.7f, t => Sin(SweepPhase(t, 220, 520, .12f)) * Ad(t, .02f, .15f));
        return Mix((.7f, whoosh), (.5f, arp), (.3f, glide));
    }

    static float[] Pop()
    {
        var noise = new Noise(53);
        var band = new Filter(Pass.Band, 1500, .7f);
        var low = new Filter(Pass.Low, 5000);
        var puffLow = new Filter(Pass.Low, 700);
        var snap = Render(.06f, t => low.Run(band.Run(noise.White())) * Ad(t, .003f, .008f));
        var pok = Render(.15f, t => Sin(SweepPhase(t, 560, 170, .02f)) * Ad(t, .003f, .03f));
        var puff = Render(.18f, t => puffLow.Run(noise.Pink()) * Ad(t, .004f, .05f));
        return Mix((.8f, snap), (.55f, pok), (.35f, puff));
    }

    static float[] Boom()
    {
        var noise = new Noise(61);
        var blastLow = new Filter(Pass.Low, 1500);
        var rumbleLow = new Filter(Pass.Low, 520, .8f);
        var sub = Render(2.4f, t => Saturate(Sin(SweepPhase(t, 85, 30, .16f)), 1.8f) * Ad(t, .005f, .6f));
        var blast = Render(.5f, t => blastLow.Run(noise.Pink(), 220 + 1300 * Exp(-t / .06f)) * Ad(t, .004f, .09f));
        var rumble = Render(2.4f, t =>
            rumbleLow.Run(noise.Brown(), 140 + 380 * Exp(-t / .5f)) * Ad(t, .04f, .75f)
            * (.75f + .25f * Sin(Tau * 2.7f * t + 1.5f * Sin(Tau * .9f * t))));
        return Mix((1, sub), (.55f, blast), (.8f, rumble));
    }

    static float[] Hit()
    {
        var noise = new Noise(67);
        var band = new Filter(Pass.Band, 2400, .7f);
        var low = new Filter(Pass.Low, 6000);
        var modes = Render(.3f, t =>
            Damped(t, 182, .06f) + .55f * Damped(t, 415, .035f) + .35f * Damped(t, 738, .022f)
            + .2f * Damped(t, 1290, .012f) + .05f * Damped(t, 2170, .045f));
        var thump = Render(.15f, t => Sin(SweepPhase(t, 100, 58, .02f)) * Ad(t, .003f, .04f));
        var tick = Render(.03f, t => low.Run(band.Run(noise.White())) * Ad(t, .002f, .003f));
        return Mix((.8f, modes), (.6f, thump), (.25f, tick));
    }

    // Rubbery "bwoop": doubles as the spawn / inflate cue and bouncy-toy impact.
    static float[] Bounce()
    {
        var tone = Render(.32f, t =>
        {
            float phase = SweepPhase(t, 210, 560, .09f) + 1.2f * Min(t / .08f, 1) * Sin(Tau * 17 * t);
            return Saturate(Sin(phase) + .18f * Sin(2 * phase), 1.3f) * Ad(t, .006f, .1f);
        });
        var bump = Render(.15f, t => Damped(t, 115, .025f));
        return Mix((.85f, tone), (.3f, bump));
    }

    // 2 s loop: every partial and LFO completes an integer number of cycles, the shimmer is crossfaded.
    static float[] Hum()
    {
        int n = 2 * Rate;
        var noise = new Noise(71);
        var band = new Filter(Pass.Band, 2300, 1.4f);
        var air = Seamless(n, () => band.Run(noise.Pink()));
        var tone = new float[n];
        for (int i = 0; i < n; i++)
        {
            float body = .5f * Osc(120, i) + .2f * Osc(240, i) + .08f * Osc(360, i) + .03f * Osc(480, i)
                + .22f * Osc(120.5, i) + .012f * (1 + Osc(1.5, i)) * Osc(1920, i);
            tone[i] = Saturate(body, 1.2f) * (1 + .08f * Osc(.5, i));
            air[i] *= .6f + .4f * Osc(1.5, i);
        }
        return Mix((1, tone), (.1f, air));
    }

    // 3 s loop of layered brown/pink noise rumble with a soft engine tone and gentle flutter.
    static float[] Jet()
    {
        int n = 3 * Rate;
        var noise = new Noise(73);
        var rumbleLow = new Filter(Pass.Low, 240);
        var rumbleHigh = new Filter(Pass.High, 30);
        var roarBand = new Filter(Pass.Band, 650, .7f);
        var airLow = new Filter(Pass.Low, 1600);
        var rumble = Seamless(n, () => rumbleHigh.Run(rumbleLow.Run(noise.Brown())));
        var roar = Seamless(n, () => roarBand.Run(noise.Pink()));
        var air = Seamless(n, () => airLow.Run(noise.Pink()));
        var tone = new float[n];
        for (int i = 0; i < n; i++)
        {
            tone[i] = .7f * Osc(55, i) + .3f * Osc(110, i);
        }

        var jet = Mix((1, rumble), (.35f, roar), (.1f, air), (.25f, tone));
        for (int i = 0; i < n; i++)
        {
            jet[i] *= 1 + .05f * Osc(7, i) + .03f * Osc(11, i);
        }

        return jet;
    }

    // 24 s (8 bars @ 80 BPM) of Rhodes, marimba and soft bass in F; notes and reverb wrap around the loop.
    static float[] Music()
    {
        const float beat = .75f;
        int n = (int)(32 * beat * Rate);
        var rhodes = new float[n];
        var mallets = new float[n];
        var bass = new float[n];
        int[][] chords = [[57, 60, 64, 67], [53, 57, 60, 64], [57, 60, 62, 65], [58, 62, 65, 67]];
        int[] roots = [41, 38, 34, 36];
        int[] melody =
        [
            72, -1, 76, 79, -1, 77, 76, -1, 72, -1, 69, -1, 67, -1, -1, -1,
            74, -1, 77, 81, -1, 79, 77, -1, 76, -1, 74, -1, 72, -1, -1, -1,
            74, -1, 77, 81, -1, 84, 81, -1, 79, -1, 77, -1, 74, -1, -1, -1,
            79, -1, 77, 74, -1, 72, 70, -1, 67, -1, 70, -1, 74, -1, -1, -1
        ];
        var human = new Random(5);
        float Humanize() => .008f * human.NextSingle();
        // Repeated notes share one rendering per timbre layer; humanized velocity only scales the copy.
        var rendered = new Dictionary<(Func<float, float, float, float>, int, float, float), float[]>();
        void Note(float[] loop, float start, float length, int key, float layer, float gain, Func<float, float, float, float> voice)
        {
            if (!rendered.TryGetValue((voice, key, length, layer), out var note))
            {
                int count = (int)(length * Rate), release = (int)(.08f * Rate);
                float freq = Hz(key);
                note = new float[count];
                for (int j = 0; j < count; j++)
                {
                    note[j] = voice(j / (float)Rate, freq, layer) * Min(1, (count - j) / (float)release);
                }

                rendered[(voice, key, length, layer)] = note;
            }
            int first = (int)(start * Rate);
            for (int j = 0; j < note.Length; j++)
            {
                loop[(first + j) % loop.Length] += gain * note[j];
            }
        }
        for (int bar = 0; bar < 8; bar++)
        {
            int chord = bar / 2;
            float start = bar * 4 * beat;
            for (int k = 0; k < 4; k++)
            {
                int key = chords[chord][k];
                Note(rhodes, start + k * .011f + Humanize(), 2.6f, key, .92f, .92f + .08f * human.NextSingle(), Rhodes);
                Note(rhodes, start + 2.5f * beat + k * .009f + Humanize(), 1.6f, key, .55f, .9f + .1f * human.NextSingle(), Rhodes);
            }
            Note(bass, start, 1.5f, roots[chord], .9f, 1, Bass);
            Note(bass, start + 2 * beat, 1.3f, roots[chord] + 7, .6f, 1, Bass);
            for (int s = 0; s < 8; s++)
            {
                if (melody[bar * 8 + s] is var key and > 0)
                {
                    Note(mallets, start + s * beat / 2 + Humanize(), 1.4f, key, s % 2 == 0 ? .8f : .6f, .9f + .1f * human.NextSingle(), Marimba);
                }
            }
        }
        for (int i = 0; i < n; i++)
        {
            rhodes[i] *= 1 + .1f * Osc(4.5, i);
        }

        var rhodesLow = new Filter(Pass.Low, 2600);
        var malletLow = new Filter(Pass.Low, 5000);
        var bassLow = new Filter(Pass.Low, 400);
        Circular(rhodes, rhodesLow.Run);
        Circular(mallets, malletLow.Run);
        Circular(bass, bassLow.Run);
        var dry = Mix((.55f, rhodes), (.4f, mallets), (.4f, bass));
        var wet = (float[])dry.Clone();
        Circular(wet, new Reverb().Process);
        return Mix((1, dry), (.35f, wet));
    }

    // Soft 1:1 FM tine whose "bark" index decays into a round sine sustain.
    static float Rhodes(float t, float f, float v)
    {
        float carrier = Wrap(f * t), index = (.25f + 1.3f * v) * Exp(-t / .3f) + .12f;
        return v * Ad(t, .003f, 1.4f) * (Sin(carrier + index * Sin(carrier)) + .12f * Exp(-t / .5f) * Sin(2 * carrier));
    }

    // Tuned-bar modes (1 : 3.93 : 9.15) with the upper modes dying quickly for a soft mallet.
    static float Marimba(float t, float f, float v) =>
        v * (Ad(t, .003f, .42f) * Sin(Wrap(f * t)) + .25f * Ad(t, .003f, .06f) * Sin(Wrap(3.93f * f * t))
            + .05f * Ad(t, .003f, .018f) * Sin(Wrap(9.15f * f * t)));

    static float Bass(float t, float f, float v)
    {
        float phase = Wrap(f * t);
        return v * Ad(t, .01f, .8f) * (Sin(phase) + .3f * Sin(2 * phase) + .08f * Sin(3 * phase));
    }

    // Cycles -> radians in [0, Tau), keeping Sin on its fast small-argument path.
    static float Wrap(float cycles) => Tau * (cycles - Floor(cycles));

    static float Hz(int key) => 440 * Pow(2, (key - 69) / 12f);

    static float[] Render(float seconds, Func<float, float> wave)
    {
        var pcm = new float[(int)(seconds * Rate)];
        for (int i = 0; i < pcm.Length; i++)
        {
            pcm[i] = wave(i / (float)Rate);
        }

        return pcm;
    }

    static float[] Mix(params (float Gain, float[] Layer)[] parts)
    {
        var mix = new float[parts.Max(p => p.Layer.Length)];
        foreach (var (gain, layer) in parts)
        {
            float peak = PeakOf(layer);
            if (peak <= 0)
            {
                continue;
            }

            for (int i = 0; i < layer.Length; i++)
            {
                mix[i] += gain * layer[i] / peak;
            }
        }
        return mix;
    }

    // Renders length + crossfade samples (after filter warm-up) and folds the tail into the head with an equal-power fade.
    static float[] Seamless(int length, Func<float> source)
    {
        int fade = Rate / 5, warmup = Rate / 4;
        for (int i = 0; i < warmup; i++)
        {
            source();
        }

        var raw = new float[length + fade];
        for (int i = 0; i < raw.Length; i++)
        {
            raw[i] = source();
        }

        var loop = raw[..length];
        for (int i = 0; i < fade; i++)
        {
            float w = (i + .5f) / fade;
            loop[i] = loop[i] * Sqrt(w) + raw[length + i] * Sqrt(1 - w);
        }
        return loop;
    }

    // Runs a stateful process over the loop twice so its state at the seam matches the wrapped signal.
    static void Circular(float[] loop, Func<float, float> process)
    {
        foreach (float x in loop)
        {
            process(x);
        }

        for (int i = 0; i < loop.Length; i++)
        {
            loop[i] = process(loop[i]);
        }
    }

    static void Finish(float[] pcm, float peakDb, bool loop)
    {
        if (!loop)
        {
            float r = 1 - Tau * 12 / Rate, x1 = 0, y1 = 0;
            for (int i = 0; i < pcm.Length; i++)
            {
                float y = pcm[i] - x1 + r * y1;
                x1 = pcm[i];
                pcm[i] = y1 = y;
            }
        }
        float peak = PeakOf(pcm), drive = 1.3f, gain = Pow(10, peakDb / 20) / Tanh(drive);
        if (peak <= 0)
        {
            return;
        }

        for (int i = 0; i < pcm.Length; i++)
        {
            pcm[i] = gain * Tanh(drive * pcm[i] / peak);
        }

        if (loop)
        {
            return;
        }

        int fadeIn = Math.Min(pcm.Length, (int)(.004f * Rate)), fadeOut = Math.Min(pcm.Length, (int)(.012f * Rate));
        for (int i = 0; i < fadeIn; i++)
        {
            pcm[i] *= .5f - .5f * Cos(PI * i / fadeIn);
        }

        for (int i = 0; i < fadeOut; i++)
        {
            pcm[^(i + 1)] *= .5f - .5f * Cos(PI * i / fadeOut);
        }
    }

    static byte[] Encode(float[] pcm)
    {
        using var bytes = new MemoryStream(44 + pcm.Length * 2);
        using var wav = new BinaryWriter(bytes);
        wav.Write("RIFF"u8);
        wav.Write(36 + pcm.Length * 2);
        wav.Write("WAVEfmt "u8);
        wav.Write(16);
        wav.Write((short)1);
        wav.Write((short)1);
        wav.Write(Rate);
        wav.Write(Rate * 2);
        wav.Write((short)2);
        wav.Write((short)16);
        wav.Write("data"u8);
        wav.Write(pcm.Length * 2);
        Random dither = new(107);
        foreach (float sample in pcm)
        {
            float tpdf = dither.NextSingle() - dither.NextSingle();
            wav.Write((short)Math.Clamp(MathF.Round(sample * 32767 + tpdf), -32767, 32767));
        }
        return bytes.ToArray();
    }

    static float PeakOf(float[] pcm)
    {
        float peak = 0;
        foreach (float x in pcm)
        {
            peak = Max(peak, Abs(x));
        }

        return peak;
    }

    // Raised-cosine attack into exponential decay; zero before the onset.
    static float Ad(float t, float attack, float decay) =>
        t < 0 ? 0 : t < attack ? .5f - .5f * Cos(PI * t / attack) : Exp(-(t - attack) / decay);

    static float Damped(float t, float freq, float decay) => t < 0 ? 0 : Sin(Tau * freq * t) * Exp(-t / decay);

    // Phase (radians) of an exponential glide from one frequency to another.
    static float SweepPhase(float t, float from, float to, float tau) =>
        t < 0 ? 0 : Tau * (to * t + (from - to) * tau * (1 - Exp(-t / tau)));

    static float Saturate(float x, float drive) => Tanh(drive * x) / Tanh(drive);

    static float Osc(double freq, int i) => (float)Math.Sin(Math.Tau * (freq * i / Rate % 1));

    enum Pass { Low, High, Band }

    sealed class Filter(Pass pass, float freq, float q = .7071f)
    {
        float b0, b1, b2, a1, a2, z1, z2, tunedFreq = -1, tunedQ = -1;

        public float Run(float x) => Run(x, freq, q);

        public float Run(float x, float cutoff) => Run(x, cutoff, q);

        public float Run(float x, float cutoff, float resonance)
        {
            if (cutoff != tunedFreq || resonance != tunedQ)
            {
                Tune(cutoff, resonance);
            }

            float y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }

        void Tune(float cutoff, float resonance)
        {
            tunedFreq = cutoff;
            tunedQ = resonance;
            double w = Math.Tau * Math.Clamp(cutoff, 10, Rate * .45) / Rate, cos = Math.Cos(w);
            double alpha = Math.Sin(w) / (2 * resonance), a0 = 1 + alpha;
            (double n0, double n1, double n2) = pass switch
            {
                Pass.Low => ((1 - cos) / 2, 1 - cos, (1 - cos) / 2),
                Pass.High => ((1 + cos) / 2, -(1 + cos), (1 + cos) / 2),
                _ => (alpha, 0d, -alpha)
            };
            b0 = (float)(n0 / a0);
            b1 = (float)(n1 / a0);
            b2 = (float)(n2 / a0);
            a1 = (float)(-2 * cos / a0);
            a2 = (float)((1 - alpha) / a0);
        }
    }

    sealed class Noise(int seed)
    {
        readonly Random rng = new(seed);
        float p0, p1, p2, p3, p4, p5, p6, brown;

        public float White() => rng.NextSingle() * 2 - 1;

        // Paul Kellet's refined pink filter.
        public float Pink()
        {
            float w = White();
            p0 = .99886f * p0 + w * .0555179f;
            p1 = .99332f * p1 + w * .0750759f;
            p2 = .969f * p2 + w * .153852f;
            p3 = .8665f * p3 + w * .3104856f;
            p4 = .55f * p4 + w * .5329522f;
            p5 = -.7616f * p5 - w * .016898f;
            float pink = p0 + p1 + p2 + p3 + p4 + p5 + p6 + w * .5362f;
            p6 = w * .115926f;
            return pink * .11f;
        }

        public float Brown()
        {
            brown = (brown + .02f * White()) / 1.02f;
            return brown * 3.5f;
        }
    }

    // Small Freeverb-style mono room: damped combs into series allpasses.
    sealed class Reverb
    {
        readonly float[][] combs = [new float[1557], new float[1617], new float[1491], new float[1422]];
        readonly float[][] allpasses = [new float[556], new float[441], new float[341]];
        readonly int[] combAt = new int[4], allpassAt = new int[3];
        readonly float[] damp = new float[4];

        public float Process(float x)
        {
            float y = 0;
            for (int k = 0; k < combs.Length; k++)
            {
                var line = combs[k];
                float o = line[combAt[k]];
                damp[k] = .7f * o + .3f * damp[k];
                line[combAt[k]] = x + .84f * damp[k];
                combAt[k] = (combAt[k] + 1) % line.Length;
                y += o;
            }
            for (int k = 0; k < allpasses.Length; k++)
            {
                var line = allpasses[k];
                float buffered = line[allpassAt[k]];
                line[allpassAt[k]] = y + .5f * buffered;
                allpassAt[k] = (allpassAt[k] + 1) % line.Length;
                y = buffered - y;
            }
            return y * .25f;
        }
    }
}
