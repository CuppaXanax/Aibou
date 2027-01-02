namespace SixPence;

// Exactly one producer per queue (window, WinMM or song player); only the audio thread touches voice state.
public sealed class NoteQueue
{
    readonly int[] buffer = new int[512];
    int write, read, overflow;

    public void Send(int packed)
    {
        int next = (write + 1) & 511;
        if (next == Volatile.Read(ref read))
        { Interlocked.Exchange(ref overflow, 1); return; }
        buffer[write] = packed;
        Volatile.Write(ref write, next);
    }

    public bool TryRead(out int packed)
    {
        if (Volatile.Read(ref overflow) != 0)
        {
            Volatile.Write(ref read, Volatile.Read(ref write));
            Interlocked.Exchange(ref overflow, 0);
            packed = 0;
            return true;
        }
        packed = 0;
        if (read == Volatile.Read(ref write))
        {
            return false;
        }

        packed = buffer[read];
        Volatile.Write(ref read, (read + 1) & 511);
        return true;
    }
}

public sealed class Performance(Rig rig)
{
    public readonly Rig Rig = rig;
    public readonly NoteQueue Keys = new(), Midi = new(), Song = new();
    public volatile float Pick = .8f, KeyboardBend, KeyboardMod;
    public volatile bool Fixed;
    public volatile int LastMessage, Messages;
    public volatile string Device = "NO MIDI", Audio = "STARTING";
    public volatile int Underruns;
    public volatile float Cpu, Peak;
    float wheel, pitch;
    readonly int[] down = new int[128];
    volatile Practice? practice;
    public Practice? Practice { get => practice; set => practice = value; }

    /// <summary>Handles waiting notes, and moves any practice on by the audio about to be rendered.</summary>
    public void Drain(int frames = 0)
    {
        while (Keys.TryRead(out int k))
        {
            Dispatch(k, 1);
        }

        while (Midi.TryRead(out int m))
        {
            LastMessage = m;
            Messages++;
            Dispatch(m, 2);
        }
        while (Song.TryRead(out int s))
        {
            LastMessage = s;
            Messages++;
            Dispatch(s, 4);
        }
        practice?.Advance(this, frames / (double)Rig.Rate);
        Rig.Bend = Math.Clamp(KeyboardBend + pitch, -2, 2);
        Rig.Mod = Math.Max(KeyboardMod, wheel);
    }

    internal void Dispatch(int msg, int source)
    {
        int kind = msg & 240, n = (msg >> 8) & 127, v = (msg >> 16) & 127;
        if (source != 4 && (kind is 128 or 144) && practice is { } lesson)
        {
            n = lesson.Map(this, n, kind == 144 && v > 0);
        }

        if (msg == 0 || (kind == 176 && n is 120 or 123))
        {
            Rig.Silence();
            wheel = pitch = 0;
            Array.Clear(down);
            practice?.Release();
        }
        else if (kind == 144 && v > 0)
        {
            down[n] |= source;
            Rig.On(n, source == 1 || source == 2 && Fixed ? Pick : v / 127f);
        }
        else if (kind == 128 || kind == 144)
        {
            down[n] &= ~source;
            if (down[n] == 0)
            {
                Rig.Off(n);
            }
        }
        else if (kind == 224)
        {
            pitch = ((n + 128 * v) - 8192) / 4096f;
        }
        else if (kind == 176 && n == 1)
        {
            wheel = v / 127f;
        }
    }
}
