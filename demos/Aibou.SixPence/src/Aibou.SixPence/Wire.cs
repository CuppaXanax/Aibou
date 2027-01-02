using System.Numerics;
using V = System.Numerics.Vector<float>;

namespace SixPence;

// Pinned stiff string. Each (q, v) is (angular frequency * displacement, velocity).
// Rotating this energy-normalized pair avoids the low-frequency drift of a two-pole recurrence.
public sealed class Wire
{
    public static ReadOnlySpan<int> Open => [40, 45, 50, 55, 59, 64];
    static ReadOnlySpan<float> Stiffness => [.000186f, .000119f, .000081f, .000155f, .000076f, .000041f];
    static ReadOnlySpan<float> Coils => [.147f, .091f, .033f]; // metres from bridge
    static ReadOnlySpan<float> Sensitivity => [.89f, 1, 1.07f];
    const int Partials = 48;
    const float Scale = .6096f;
    struct Modes
    {
        public V Q, Vel, Cos, Sin, Coil, Force;
    }

    readonly Modes[] modes = new Modes[Partials * 2 / V.Count];
    readonly int index, rate;
    int blocks, lastSwitches = -1, contact, mute;
    float length, lastBend = 999, fundamental, scrape;
    uint rng = 7654321;
    public int Note { get; private set; }
    public int Fret => Note - Open[index];
    public bool Held { get; private set; }
    public float Motion { get; private set; }

    public Wire(int sampleRate, int number)
    {
        rate = sampleRate;
        index = number;
        Play(Open[index], 0, .15f, false);
        Held = false;
        Update(0, 6);
    }

    public void Play(int note, float strength, float position, bool legato)
    {
        float impulse = legato ? (note > Note ? .19f : .33f) : 1;
        Note = note;
        Held = true;
        mute = 0;
        length = Scale * MathF.Pow(2, -Fret / 12f);
        fundamental = 440 * MathF.Pow(2, (Note - 69) / 12f);
        lastSwitches = -1;
        lastBend = 999;
        contact = legato ? 0 : rate / 350;
        scrape = strength * .027f;
        float p = Math.Clamp(position * Scale / length, .035f, .88f);
        for (int i = 0; i < modes.Length; i++)
        {
            ref var m = ref modes[i];
            m.Q *= legato ? .77f : .03f;
            m.Vel *= legato ? .77f : .03f;
            for (int j = 0; j < V.Count; j++)
            {
                int k = i * V.Count + j, n = k / 2 + 1;
                // Fourier coefficients of triangular displacement, converted to energy coordinates.
                float q = strength * impulse * MathF.Sin(MathF.PI * n * p) / (n * MathF.Sqrt(p * (1 - p)));
                m.Q = m.Q.WithElement(j, m.Q[j] + q * ((k & 1) == 0 ? .32f : .115f));
            }
        }
    }

    public void Stop()
    {
        if (Held)
        {
            mute = rate / 5;
        }

        Held = false;
    }

    // Coefficients are only rebuilt when a control changes, not once per sample.
    public void Update(float bend, int switches)
    {
        bool pitch = Math.Abs(lastBend - bend) > .0007f;
        bool wiring = lastSwitches != switches;
        if (!pitch && !wiring)
        {
            return;
        }

        lastSwitches = switches;
        if (pitch)
        {
            lastBend = bend;
        }

        float b = Stiffness[index] * Scale * Scale / (length * length);
        float baseHz = fundamental * MathF.Pow(2, bend / 12);
        blocks = 0;
        for (int i = 0; i < modes.Length; i++)
        {
            ref var m = ref modes[i];
            for (int j = 0; j < V.Count; j++)
            {
                int k = i * V.Count + j, n = k / 2 + 1;
                bool side = (k & 1) != 0;
                float hz = baseHz * n * MathF.Sqrt((1 + b * n * n) / (1 + b)) * (side ? 1.00145f : 1);
                if (hz >= rate * .455f)
                {
                    m.Q = m.Q.WithElement(j, 0);
                    m.Vel = m.Vel.WithElement(j, 0);
                    m.Coil = m.Coil.WithElement(j, 0);
                    m.Force = m.Force.WithElement(j, 0);
                    continue;
                }
                blocks = i + 1;
                if (pitch)
                {
                    float loss = (side ? .43f : .69f) + .00021f * hz + .00000044f * hz * hz;
                    float radius = MathF.Exp(-loss / rate);
                    var (s, c) = MathF.SinCos(2 * MathF.PI * hz / rate);
                    m.Cos = m.Cos.WithElement(j, c * radius);
                    m.Sin = m.Sin.WithElement(j, s * radius);
                    m.Force = m.Force.WithElement(j, (side ? .35f : 1) / n);
                }
                float sensitivity = 0;
                for (int c = 0; c < 3; c++)
                {
                    if ((switches & (1 << c)) != 0)
                    {
                        sensitivity += ((switches & (8 << c)) == 0 ? 1 : -1) * Sensitivity[c] * MathF.Sin(MathF.PI * n * Coils[c] / length);
                    }
                }

                float aperture = MathF.PI * n * .005f / length;
                m.Coil = m.Coil.WithElement(j, sensitivity * MathF.Sin(aperture) / aperture * (side ? .48f : 1));
            }
        }
    }

    public float Tick(float force, out float bridge)
    {
        // The picking hand damps idle strings, but leaves them free to resonate sympathetically.
        float drag = Held ? 1 : 1 - 6f / rate;
        if (mute > 0)
        {
            drag = 1 - 44f / rate;
            if (--mute == 0)
            {
                int switches = lastSwitches;
                Play(Open[index], 0, .15f, false);
                Held = false;
                Update(0, switches);
            }
        }
        if (contact > 0)
        {
            rng = unchecked(rng * 1664525 + 1013904223);
            force += ((rng >> 8) / 8388608f - 1) * scrape * (350f * contact-- / rate);
        }
        var output = V.Zero;
        var end = V.Zero;
        var push = new V(force);
        for (int i = 0; i < blocks; i++)
        {
            ref var m = ref modes[i];
            var q = m.Q;
            var v = m.Vel + push * m.Force;
            m.Q = (q * m.Cos + v * m.Sin) * drag;
            m.Vel = (v * m.Cos - q * m.Sin) * drag;
            output += m.Coil * m.Vel;
            end += m.Q * m.Force;
        }
        Motion = modes[0].Q[0];
        bridge = Vector.Sum(end);
        return Vector.Sum(output);
    }

}
