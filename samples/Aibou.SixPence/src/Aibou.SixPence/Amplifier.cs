namespace SixPence;

public sealed class Amplifier
{
    // Four polyphase branches of a Blackman-windowed sinc on both sides of the valves.
    const int N = 24;
    readonly float[] taps = new float[4 * N], input = new float[N], history = new float[4 * N];
    readonly float shelf, coupling, cabinet, sag, potRate, loading;
    Resonator pickup, presence, cone, box, mid;
    int head;
    float low, bias, supply, bass, wiper, knob = -1;

    // Trapezoidal state-variable integration of a damped second-order system.
    struct Resonator
    {
        readonly float g, norm, damping;
        float velocity, position;

        public Resonator(int rate, float hz, float q)
        {
            g = MathF.Tan(MathF.PI * hz / rate);
            damping = 1 / q;
            norm = 1 / (1 + g * (damping + g));
        }

        public float Tick(float x, bool band = false)
        {
            float v = (velocity + g * (x - position)) * norm;
            float y = position + g * v;
            velocity = 2 * v - velocity;
            position = 2 * y - position;
            return band ? v * damping : y;
        }
    }

    public Amplifier(int rate)
    {
        float Pole(float hz) => 1 - MathF.Exp(-2 * MathF.PI * hz / (4 * rate));
        // Effective coil and cable, with losses from winding and volume/input loading.
        const float inductance = 2.8f, capacitance = 680e-12f;
        pickup = new(4 * rate, 1 / (2 * MathF.PI * MathF.Sqrt(inductance * capacitance)), 1.32f);
        potRate = 1 / (.003f * rate);
        loading = 4 * rate * 33000 * capacitance;
        shelf = Pole(850);
        coupling = Pole(72);
        presence = new(4 * rate, 3100, 1.18f);
        cone = new(4 * rate, 5300, 1.72f);
        cabinet = Pole(65);
        box = new(4 * rate, 139, 2.2f);
        mid = new(4 * rate, 1040, 2.1f);
        sag = Pole(6);
        for (int k = 0; k < 4 * N; k++)
        {
            double x = (k - (4 * N - 1) * .5) * .22;
            double a = 2 * Math.PI * k / (4 * N - 1);
            taps[k] = (float)(.22 * Math.Sin(Math.PI * x) / (Math.PI * x) * (.42 - .5 * Math.Cos(a) + .08 * Math.Cos(2 * a)));
        }
    }

    static float Valve(float x) => x / MathF.Sqrt(1 + x * x);

    public float Tick(float signal, float drive, float guitarVolume = 1)
    {
        if (knob < 0 || Math.Abs(guitarVolume - knob) < .00001f)
        {
            knob = guitarVolume;
        }
        else
        {
            knob += potRate * (guitarVolume - knob);
        }
        // Mild audio taper and the divider's Thevenin resistance driving cable capacitance.
        float tap = knob * (.8f + .2f * knob);
        float charge = 1 / (1 + loading * tap * (1 - tap));
        input[head] = signal;
        float y = 0;
        for (int phase = 0; phase < 4; phase++)
        {
            float sample = 0;
            int offset = head;
            for (int i = phase; i < taps.Length; i += 4)
            {
                sample += input[offset] * taps[i];
                if (--offset < 0)
                {
                    offset = N - 1;
                }
            }
            sample *= 4;
            wiper += charge * (tap * pickup.Tick(sample) - wiper);
            low += shelf * (wiper - low);
            float booster = Valve((wiper - .69f * low) * (1.1f + drive * 6) + .13f) - .128915f;
            bias += coupling * (booster - bias);
            float power = Valve((booster - bias) * (.9f + drive * 4) / (1 + 1.4f * supply));
            supply += sag * (power * power - supply);
            bass += cabinet * (power - bass);
            float speaker = cone.Tick(presence.Tick(power - bass));
            history[4 * head + phase] = .42f * (speaker + 2.8f * box.Tick(speaker, band: true)
                + .46f * mid.Tick(speaker, band: true));
            offset = head;
            for (int i = 3 - phase; i < taps.Length; i += 4)
            {
                y += history[4 * offset + phase] * taps[i];
                if (--offset < 0)
                {
                    offset = N - 1;
                }
            }
        }
        if (++head == N)
        {
            head = 0;
        }

        return y;
    }
}

// Separate amps for the repeats: one delay to the left, two to the right, the live guitar in the middle.
internal sealed class LongEcho(int rate)
{
    readonly float[] line = new float[(int)(rate * (2 * Rig.LongestEcho + .05f))];
    readonly float glide = 1 - MathF.Exp(-1f / (.12f * rate)), fade = 1 - MathF.Exp(-1f / (.02f * rate)),
        tone = 1 - MathF.Exp(-2 * MathF.PI * 4200 / rate);
    int head;
    float delay = -1, mix, colour;

    public void Tick(float send, float level, bool on, float seconds, ref float left, ref float right)
    {
        if (!on && mix == 0)
        {
            return;
        }

        mix += fade * ((on ? 1 : 0) - mix);
        if (!on && mix < .0001f)
        {
            mix = colour = 0;
            delay = -1;
            Array.Clear(line);
            return;
        }
        delay = delay < 0 ? seconds : delay + glide * (seconds - delay);
        colour += tone * (send - colour);
        line[head] = colour / level;
        float first = .84f * Tape.Tap(line, head - rate * delay), second = .76f * Tape.Tap(line, head - 2 * rate * delay);
        if (++head == line.Length)
        {
            head = 0;
        }

        left += mix * (level * Tape.Limit(.8f * (left / level + first)) - left);
        right += mix * (level * Tape.Limit(.8f * (right / level + second)) - right);
    }
}

internal sealed class Tape(int rate, float roomSend = 1)
{
    readonly float[] line = new float[rate];
    readonly float[] room = new float[rate * 60 / 1000 + 1];
    int head, micHead;
    float flutter, colour, reflected;

    internal static float Tap(float[] samples, float t)
    {
        // Wrap the integer index only: adding the buffer length to a tiny negative
        // fraction can otherwise round up to the (out-of-bounds) buffer length.
        int i = (int)MathF.Floor(t);
        float fraction = t - i;
        if (i < 0)
        {
            i += samples.Length;
        }

        return samples[i] + fraction * (samples[i + 1 == samples.Length ? 0 : i + 1] - samples[i]);
    }

    float Reflection(float seconds) => Tap(room, micHead - rate * seconds);

    public float Tick(float mono, float amount, out float right)
    {
        flutter += 4.46f / rate;
        if (flutter > 2 * MathF.PI)
        {
            flutter -= 2 * MathF.PI;
        }

        float wow = .00045f * MathF.Sin(flutter);
        float a = Tap(line, head - rate * (.302f + wow));
        float b = Tap(line, head - rate * (.453f - wow));
        colour += .33f * (mono + .59f * b - colour);
        line[head] = colour / MathF.Sqrt(1 + colour * colour);
        if (++head == rate)
        {
            head = 0;
        }
        // Short, darkened reflections in the two mic paths. Fixed geometry, not an IR.
        reflected += .33f * (mono - reflected);
        room[micHead] = roomSend * reflected;
        float earlyL = .52f * Reflection(.0073f) - .43f * Reflection(.0171f) + .36f * Reflection(.0311f) - .27f * Reflection(.052f);
        float earlyR = -.49f * Reflection(.0112f) + .46f * Reflection(.0233f) + .34f * Reflection(.037f) - .28f * Reflection(.059f);
        if (++micHead == room.Length)
        {
            micHead = 0;
        }

        right = Limit(mono + earlyR + amount * (b + .22f * a));
        return Limit(mono + earlyL + amount * (a + .22f * b));
    }

    internal static float Limit(float v) => .94f * v / MathF.Sqrt(MathF.Sqrt(1 + v * v * v * v));
}
