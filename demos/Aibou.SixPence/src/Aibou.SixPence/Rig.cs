namespace SixPence;

public sealed class Rig
{
    public const float ShortestEcho = .3f, LongestEcho = 1.2f;
    public readonly int Rate;
    public readonly Wire[] Strings = new Wire[6];
    readonly Wire[] choir = new Wire[12];
    readonly Amplifier amp, thirdAmp, fifthAmp;
    readonly Tape tape, thirdTape, fifthTape;
    readonly LongEcho longEcho;
    readonly float[] room;
    readonly int[] assigned = new int[128], order = new int[128];
    readonly float[] strengths = new float[128];
    float phase, bridge, arm, bend, blend, returnBass;
    readonly float returnPole;
    int sequence, latest = -1, count, head, solo = -1;
    bool stacked, minor;
    int tonic;

    public volatile int Switches = 6;
    public volatile float Position = .23f, Drive = .58f, Echo = .23f, Feedback = .12f, Arm, Bend, Mod, Volume = .65f;
    public volatile float GuitarVolume = 1;
    public volatile bool Harmony, Chord, Minor = true, Repeats;
    public volatile float RepeatTime = .8f;
    public volatile int Tonic = 9;
    public int Lead => latest;
    internal (int Third, int Fifth) Voicing => solo < 0 ? default : (choir[solo].Note, choir[solo + 6].Note);

    public Rig(int rate)
    {
        Rate = rate;
        amp = new(rate);
        returnPole = 1 - MathF.Exp(-2 * MathF.PI * 230 / rate);
        thirdAmp = new(rate);
        fifthAmp = new(rate);
        tape = new(rate);
        // A closer mic balance on the overdubs preserves their stereo placement.
        thirdTape = new(rate, .25f);
        fifthTape = new(rate, .25f);
        longEcho = new(rate);
        room = new float[rate * 7 / 1000];
        Array.Fill(assigned, -1);
        for (int i = 0; i < 6; i++)
        {
            Strings[i] = new(rate, i);
        }

        for (int i = 0; i < 12; i++)
        {
            choir[i] = new(rate, i % 6);
        }
    }

    public void On(int note, float strength)
    {
        if (note < 40 || note > 88)
        {
            return;
        }

        int target = assigned[note];
        bool slide = false;
        if (target < 0 && !Chord && latest >= 0 && Strings[latest].Held &&
           Math.Abs(note - Strings[latest].Note) <= 2 && note - Wire.Open[latest] is >= 0 and <= 24)
        {
            slide = true;
            target = latest;
        }
        if (target < 0)
        {
            int best = int.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                int fret = note - Wire.Open[i];
                if (fret is < 0 or > 24)
                {
                    continue;
                }

                int cost = fret + (Strings[i].Held ? 100 + Math.Max(-40, order[Strings[i].Note] - sequence) : 0);
                if (cost < best)
                { best = cost; target = i; }
            }
            if (Strings[target].Held)
            {
                for (int n = 40; n <= 88; n++)
                {
                    if (assigned[n] == target)
                    {
                        assigned[n] = -1;
                    }
                }
            }
        }
        assigned[note] = target;
        order[note] = ++sequence;
        strengths[note] = strength;
        latest = target;
        Start(target, note, strength, slide);
    }

    void Start(int target, int note, float strength, bool legato)
    {
        Strings[target].Play(note, strength, Position, legato);
        if (stacked && Harmony)
        {
            Harmonize(note, strength, legato);
        }

        count = 0;
    }

    void Harmonize(int note, float strength, bool legato)
    {
        if (solo >= 0)
        { choir[solo].Stop(); choir[solo + 6].Stop(); }
        solo = 5;
        ReadOnlySpan<int> scale = minor ? [0, 2, 3, 5, 7, 8, 10, 12, 14, 15, 17, 19]
                                        : [0, 2, 4, 5, 7, 9, 11, 12, 14, 16, 17, 19];
        int offset = (note - tonic) % 12;
        int degree = 0;
        while (scale[degree + 1] <= offset)
        {
            degree++;
        }
        // Keep accidentals in the lead. Borrow from the lower degree unless it gives a second.
        if (scale[degree + 2] - offset < 3)
        {
            degree++;
        }

        int third = note - offset + scale[degree + 2];
        int fifth = note - offset + scale[degree + 4];
        if (fifth > 88)
        { third -= 12; fifth -= 12; }
        while (solo > 0 && Wire.Open[solo] > third)
        {
            solo--;
        }

        choir[solo].Play(third, .72f * strength, Position, legato);
        choir[solo + 6].Play(fifth, .65f * strength, Position * .86f, legato);
    }

    public void Off(int note)
    {
        if ((uint)note >= 128 || assigned[note] < 0)
        {
            return;
        }

        int i = assigned[note];
        assigned[note] = -1;
        if (Strings[i].Note != note)
        {
            return;
        }

        int last = -1;
        for (int n = 40; n <= 88; n++)
        {
            if (assigned[n] == i && (last < 0 || order[n] > order[last]))
            {
                last = n;
            }
        }

        if (last >= 0)
        {
            latest = i;
            Start(i, last, strengths[last], true);
            return;
        }
        Strings[i].Stop();
        if (latest != i)
        {
            return;
        }

        latest = -1;
        for (int s = 0; s < 6; s++)
        {
            if (Strings[s].Held && (latest < 0 || order[Strings[s].Note] > order[Strings[latest].Note]))
            {
                latest = s;
            }
        }

        if (solo >= 0)
        {
            choir[solo].Stop();
            choir[solo + 6].Stop();
            if (latest >= 0 && stacked && Harmony)
            {
                Harmonize(Strings[latest].Note, strengths[Strings[latest].Note], true);
            }
        }
    }

    public void Silence()
    {
        Array.Fill(assigned, -1);
        latest = -1;
        foreach (var s in Strings)
        {
            s.Stop();
        }

        foreach (var s in choir)
        {
            s.Stop();
        }

        Arm = Bend = Mod = 0;
    }

    void Controls()
    {
        phase += 32 * 2 * MathF.PI * 5.6f / Rate;
        if (phase > 2 * MathF.PI)
        {
            phase -= 2 * MathF.PI;
        }

        arm += .095f * (Arm - arm);
        bend += .13f * (Bend - bend);
        float lead = bend + .31f * Mod * MathF.Sin(phase);
        int wiring = Switches;
        for (int i = 0; i < 6; i++)
        {
            Strings[i].Update(arm + (latest == i ? lead : 0), wiring);
        }

        if (stacked != Harmony || tonic != Tonic || minor != Minor)
        {
            bool legato = stacked;
            stacked = Harmony;
            tonic = Tonic;
            minor = Minor;
            if (stacked && latest >= 0)
            {
                Harmonize(Strings[latest].Note, strengths[Strings[latest].Note], legato);
            }
            else if (solo >= 0)
            { choir[solo].Stop(); choir[solo + 6].Stop(); }
        }
        if (solo >= 0)
        {
            choir[solo].Update(arm + lead - .045f, wiring);
            choir[solo + 6].Update(arm + lead + .053f, wiring);
        }
    }

    public float Sample(out float right)
    {
        if (count == 0)
        {
            Controls();
        }

        count = (count + 1) & 31;
        float sound = 0, sum = 0;
        float push = (bridge + (latest < 0 ? 0 : .000135f * Feedback * room[head])) * 48000 / Rate;
        for (int i = 0; i < 6; i++)
        {
            sound += Strings[i].Tick(push, out float force);
            sum += force;
        }
        // A compliant, lossy shared termination. Clamp the reaction, not the vibrating state.
        bridge += .24f * (.000008f * Math.Clamp(sum, -1, 1) - bridge);
        float drive = Drive, echo = Echo, guitar = GuitarVolume;
        const float inputGain = .44f;
        float cabinet = amp.Tick(inputGain * sound, drive, guitar);
        // Low-frequency pressure at the mic is not all converted to transverse string force.
        returnBass += returnPole * (cabinet - returnBass);
        room[head] = Math.Clamp(cabinet - returnBass, -1, 1);
        if (++head == room.Length)
        {
            head = 0;
        }

        float left = tape.Tick(cabinet, echo, out right);
        blend += .002f * ((stacked ? 1 : 0) - blend);
        float send = cabinet;
        if (solo >= 0)
        {
            // Complete each overdub through its own nonlinear stages before linear panning.
            float a = blend > .0001f ? thirdAmp.Tick(inputGain * choir[solo].Tick(0, out _), drive, guitar) : 0;
            float b = blend > .0001f ? fifthAmp.Tick(inputGain * choir[solo + 6].Tick(0, out _), drive, guitar) : 0;
            float al = thirdTape.Tick(a, echo, out float ar);
            float bl = fifthTape.Tick(b, echo, out float br);
            left += blend * (.61f * al + .14f * bl);
            right += blend * (.18f * ar + .53f * br);
            send += blend * (.61f * a + .53f * b);
        }
        longEcho.Tick(send, 1 + .75f * blend, Repeats, Math.Clamp(RepeatTime, ShortestEcho, LongestEcho), ref left, ref right);
        float gain = Volume / (1 + .75f * blend);
        right *= gain;
        return left * gain;
    }
}
